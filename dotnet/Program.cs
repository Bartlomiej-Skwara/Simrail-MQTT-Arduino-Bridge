using MQTTnet;
using SimRailMQTTArduinoBridge.Utils;
using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Ports;
using System.Text;

namespace SimRailMQTTArduinoBridge
{
    /*
     * @brief Bridge between Arduino pins (serial protocol) and MQTT topics.
     */
    internal static class Program
    {
        private const int MaxBufferedBytes = 1024;
        private const int PacketGapMs = 15;

        private static readonly object SerialLock = new();
        private static readonly object ReceiveLock = new();
        private static readonly List<byte> ReceiveBuffer = new();

        private static SerialPort? _serialPort;
        private static IMqttClient? _mqttClient;
        private static volatile bool _isRunning;
        private static volatile int[]? _analogReads;
        private static volatile bool[]? _digitalReads;
        private static readonly ConcurrentDictionary<int, int> _customReads = new();
        private static readonly ConcurrentDictionary<PinMapping, (double Received, double Written)> OutputStates = new();
        private static readonly ConcurrentDictionary<PinMapping, double> OutputSent = new();

        private const int ColPin = 7, ColType = 15, ColIn = 12, ColOut = 24, PwmBarLength = 10;

        /*
         * @brief A piece of console text with an optional foreground color.
         * @param Text Text to print.
         * @param Color Foreground color, or null for the default one.
         */
        private readonly record struct Seg(string Text, ConsoleColor? Color = null);

        /*
         * @brief Writes a packet to the serial port (thread-safe).
         * @param data Packet bytes.
         */
        private static void SerialWrite(byte[] data)
        {
            if (_serialPort == null || !_serialPort.IsOpen) return;
            lock (SerialLock)
            {
                _serialPort.BaseStream.Write(data);
                // The Arduino RX queue holds only a few packets; pace the writes so none are dropped.
                Thread.Sleep(PacketGapMs);
            }
        }

        /*
         * @brief Maps an MQTT value through the pin rules and writes the result to the Arduino output.
         * @param pin Output pin mapping.
         * @param mqttValue Numeric value received from MQTT.
         */
        private static void ApplyOutput(PinMapping pin, double mqttValue)
        {
            if (!pin.TryMap(mqttValue, out double result)) return;
            double written;
            if (pin.type == PinType.DigitalOutput)
            {
                written = result != 0 ? 1 : 0;
            }
            else if (pin.type == PinType.CustomOutput)
            {
                written = Math.Clamp(Math.Round(result), Protocol.CustomMin, Protocol.CustomMax);
            }
            else
            {
                double pwm = pin.pwmUnit == PwmUnit.Percent ? result * 255.0 / 100.0 : result;
                written = Math.Clamp(Math.Round(pwm), 0, 255);
            }
            OutputStates[pin] = (mqttValue, written);
        }

        /*
         * @brief Sends the pending value of an output pin to Arduino, only if it differs from the last sent value.
         *        MQTT may stream values at a high rate; this keeps the serial link (and Arduino RX queue) from flooding.
         * @param pin Output pin mapping.
         */
        private static void FlushOutput(PinMapping pin)
        {
            if (!OutputStates.TryGetValue(pin, out var state)) return;
            if (OutputSent.TryGetValue(pin, out double sent) && sent == state.Written) return;

            if (pin.type == PinType.DigitalOutput)
                SerialWrite(Protocol.SetDigitalOutput(pin.pinNumber, state.Written != 0));
            else if (pin.type == PinType.CustomOutput)
                SerialWrite(Protocol.SetCustom(pin.customId, (int)state.Written));
            else
                SerialWrite(Protocol.SetAnalogOutput(pin.pinNumber, (int)state.Written));
            OutputSent[pin] = state.Written;
        }

        /*
         * @brief Decodes an MQTT payload
         * @param payload Raw payload bytes.
         * @param value Decoded value.
         * @return True if the payload has the expected format; other payloads should be ignored.
         */
        private static bool TryParsePayload(byte[] payload, out double value)
        {
            value = 0;
            if (payload.Length != 5 || payload[0] != 0x01) return false;

            float f = BitConverter.ToSingle(payload, 1);
            if (!float.IsFinite(f)) return false;

            value = f;
            return true;
        }

        /*
         * @brief Handles bytes received from Arduino: splits them into EOT-terminated frames and decodes valid ones.
         * @param buffer Newly received bytes.
         */
        private static void OnSerialBytes(byte[] buffer)
        {
            lock (ReceiveLock)
            {
                ReceiveBuffer.AddRange(buffer);

                int eot;
                while ((eot = ReceiveBuffer.IndexOf(Protocol.EOT)) >= 0)
                {
                    byte[] frame = ReceiveBuffer.GetRange(0, eot).ToArray();
                    ReceiveBuffer.RemoveRange(0, eot + 1);
                    if (frame.Length == 0) continue;

                    byte[] body = frame[1..];
                    if (frame[0] == Protocol.FrameTelemetry && IsValidFrame(body))
                        DecodeFrame(body);
                    else if (frame[0] == Protocol.FrameCustom && IsValidCustomFrame(body))
                        DecodeCustomFrame(body);
                }

                // No delimiter in a very long run of data - garbage, drop it.
                if (ReceiveBuffer.Count > MaxBufferedBytes)
                    ReceiveBuffer.Clear();
            }
        }

        /*
         * @brief Checks that a frame is self-consistent: its length matches the counts declared inside it.
         * @param frame Frame bytes (without EOT).
         * @return True if the frame can be decoded safely.
         */
        private static bool IsValidFrame(byte[] frame)
        {
            if (frame.Length < 3) return false;
            int analogCount = frame[0];
            if (frame.Length < analogCount * 2 + 3) return false;
            int digitalCount = frame[analogCount * 2 + 1];
            int digitalBytes = frame[analogCount * 2 + 2];
            return frame.Length == Protocol.ExpectedFrameLength(analogCount, digitalCount)
                && digitalBytes == (digitalCount + 6) / 7;
        }

        /*
         * @brief Decodes a telemetry frame into analog and digital readings.
         * @param frame Frame bytes (without EOT).
         */
        private static void DecodeFrame(byte[] frame)
        {
            _isRunning = true;

            int analogCount = frame[0];
            int[] analog = new int[analogCount];
            for (int i = 0; i < analogCount; i++)
            {
                analog[i] = (frame[1 + i * 2] << 7) | frame[2 + i * 2];
            }
            _analogReads = analog;

            int digitalCount = frame[analogCount * 2 + 1];
            _digitalReads = Protocol.UnpackBytesToBools(frame, analogCount * 2 + 3, digitalCount);
        }

        /*
         * @brief Checks that a custom frame body is self-consistent: [count]{[id][int14 x2]}*count.
         * @param body Frame bytes without the frame type and EOT.
         * @return True if the frame can be decoded safely.
         */
        private static bool IsValidCustomFrame(byte[] body) =>
            body.Length >= 1 && body.Length == 1 + body[0] * Protocol.CustomEntryLength;

        /*
         * @brief Stores the received custom input values.
         * @param body Validated frame body.
         */
        private static void DecodeCustomFrame(byte[] body)
        {
            for (int i = 0; i < body[0]; i++)
            {
                int offset = 1 + i * Protocol.CustomEntryLength;
                _customReads[body[offset]] = Protocol.UnpackInt14(body, offset + 1);
            }
        }

        /*
         * @brief Publishes the mapped value of an input pin to MQTT, only when it changed.
         * @param pin Input pin mapping.
         * @param raw Raw pin reading.
         * @param lastPublished Cache of last published values.
         */
        private static void Publish(PinMapping pin, double raw, Dictionary<PinMapping, double> lastPublished)
        {
            if (_mqttClient == null || !_mqttClient.IsConnected) return;
            if (!pin.TryMap(raw, out double mapped)) return;
            if (lastPublished.TryGetValue(pin, out double last) && last == mapped) return;

            lastPublished[pin] = mapped;
            _ = _mqttClient.PublishBinaryAsync(pin.topic, Protocol.BuildMqttFloatPayload((float)mapped));
        }

        /*
         * @brief Sends pin configuration to Arduino until it starts reporting, then returns.
         * @param cfg Application configuration.
         */
        private static void Handshake(Config cfg, CancellationToken token)
        {
            while (!_isRunning && !token.IsCancellationRequested)
            {
                if (_serialPort!.IsOpen)
                {
                    if (token.WaitHandle.WaitOne(2000)) return;
                    foreach (PinMapping pin in cfg.pins)
                    {
                        switch (pin.type)
                        {
                            case PinType.DigitalInput:
                                SerialWrite(Protocol.EnableDigitalPin(pin.pinNumber, true, pin.pull == PinPull.PullUp));
                                break;
                            case PinType.DigitalOutput:
                                SerialWrite(Protocol.EnableDigitalPin(pin.pinNumber, false));
                                break;
                            case PinType.AnalogOutput:
                                SerialWrite(Protocol.EnableAnalogOutput(pin.pinNumber));
                                break;
                            case PinType.CustomInput:
                            case PinType.CustomOutput:
                                pin.TryGetArgBytes(out byte[] argBytes);
                                SerialWrite(Protocol.EnableCustom(pin.customId, pin.type == PinType.CustomInput ? pin.pollMs : 0, argBytes));
                                break;
                        }
                    }
                    SerialWrite(Protocol.Start());
                }
                token.WaitHandle.WaitOne(1000);
            }
        }

        /*
         * @brief Formats a number for the status table.
         * @param v Value to format.
         * @return Invariant-culture text.
         */
        private static string Fmt(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        /*
         * @brief Writes one table row: fixed-width columns made of colored segments, then the topic.
         * @param pin Pin label, e.g. D4 or A0.
         * @param type Pin type name.
         * @param input Input column segments.
         * @param output Output column segments.
         * @param topic MQTT topic.
         */
        private static void WriteRow(string pin, string type, Seg[] input, Seg[] output, string topic)
        {
            int width = Math.Max(Console.WindowWidth - 1, 40);
            int written = 0;

            void Write(Seg[] segs, int colWidth)
            {
                int len = 0;
                foreach (var seg in segs)
                {
                    string text = seg.Text;
                    if (written + text.Length > width) text = text[..Math.Max(width - written, 0)];
                    if (seg.Color.HasValue) Console.ForegroundColor = seg.Color.Value;
                    Console.Write(text);
                    if (seg.Color.HasValue) Console.ResetColor();
                    len += text.Length;
                    written += text.Length;
                }
                int pad = Math.Min(Math.Max(colWidth - len, 0), width - written);
                Console.Write(new string(' ', pad));
                written += pad;
            }

            Write([new Seg(pin)], ColPin);
            Write([new Seg(type)], ColType);
            Write(input, ColIn);
            Write(output, ColOut);
            Write([new Seg(topic)], 0);
            Console.WriteLine(new string(' ', Math.Max(width - written, 0)));
        }

        /*
         * @brief Writes a plain-text row (no colors).
         */
        private static void WriteRow(string pin, string type, string input, string output, string topic) =>
            WriteRow(pin, type, [new Seg(input)], [new Seg(output)], topic);

        /*
         * @brief Chooses the color for a value: red when <= 0, green when > 0.
         * @param v Value to colorize.
         * @return Console color.
         */
        private static ConsoleColor ValueColor(double v) => v <= 0 ? ConsoleColor.Red : ConsoleColor.Green;

        /*
         * @brief Builds a colored value cell, or a plain dash when there is no value.
         * @param known True if a value exists.
         * @param v The value.
         * @return Cell segments.
         */
        private static Seg[] ValueCell(bool known, double v) =>
            known ? [new Seg(Fmt(v), ValueColor(v))] : [new Seg("-")];

        /*
         * @brief Builds a PWM cell: colored number plus a bar (filled part green, background dark gray).
         * @param known True if a value exists.
         * @param pwm PWM value 0-255.
         * @return Cell segments.
         */
        private static Seg[] PwmCell(bool known, double pwm)
        {
            if (!known) return [new Seg("-")];
            int filled = (int)Math.Round(Math.Clamp(pwm, 0, 255) / 255.0 * PwmBarLength);
            return
            [
                new Seg(Fmt(pwm).PadRight(4) + " ", ValueColor(pwm)),
                new Seg(new string('\u2588', filled), ConsoleColor.Green),
                new Seg(new string('\u2591', PwmBarLength - filled), ConsoleColor.DarkGray)
            ];
        }

        /*
         * @brief Writes a section header with a column title row and separator.
         * @param title Section title.
         * @param inTitle Title of the input column.
         * @param outTitle Title of the output column.
         */
        private static void WriteSection(string title, string inTitle, string outTitle)
        {
            WriteRow("", "", "", "", "");
            WriteRow($"== {title} ==", "", "", "", "");
            WriteRow("Pin", "Type", inTitle, outTitle, "Topic");
            WriteRow(new string('-', ColPin - 1), new string('-', ColType - 1), new string('-', ColIn - 1), new string('-', ColOut - 1), new string('-', 30));
        }

        /*
         * @brief Main loop: renders a tabular status screen and publishes input changes to MQTT every 100 ms.
         * @param analogInputPins Configured analog inputs.
         * @param digitalInputPins Configured digital inputs sorted by pin number (Arduino report order).
         * @param outputPins Configured outputs (digital and PWM).
         * @param token Cancellation token stopping the loop.
         */
        private static void RunLoop(List<PinMapping> analogInputPins, List<PinMapping> digitalInputPins, List<PinMapping> customInputPins, List<PinMapping> outputPins, CancellationToken token)
        {
            var lastPublished = new Dictionary<PinMapping, double>();
            Console.OutputEncoding = Encoding.UTF8;
            Console.Clear();
            Console.CursorVisible = false;

            while (_isRunning && !token.IsCancellationRequested)
            {
                var analog = _analogReads;
                var digital = _digitalReads;
                if (analog != null && digital != null)
                {
                    Console.SetCursorPosition(0, 0);

                    bool connected = _mqttClient!.IsConnected;
                    WriteRow("MQTT:", "", [new Seg(connected ? "connected" : "disconnected", connected ? ConsoleColor.Green : ConsoleColor.Red)], [new Seg("")], "");

                    WriteSection("INPUTS", "Pin value", "Published");
                    foreach (var pin in analogInputPins)
                    {
                        if (pin.pinNumber < 0 || pin.pinNumber >= analog.Length) continue;
                        double raw = analog[pin.pinNumber];
                        bool ok = pin.TryMap(raw, out double m);
                        WriteRow($"A{pin.pinNumber}", pin.type.ToString(), [new Seg(Fmt(raw))], ValueCell(ok, m), pin.topic);
                        Publish(pin, raw, lastPublished);
                    }

                    for (int i = 0; i < digitalInputPins.Count && i < digital.Length; i++)
                    {
                        var pin = digitalInputPins[i];
                        double raw = digital[i] ? 1 : 0;
                        bool ok = pin.TryMap(raw, out double m);
                        WriteRow($"D{pin.pinNumber}", pin.type.ToString(), [new Seg(Fmt(raw))], ValueCell(ok, m), pin.topic);
                        Publish(pin, raw, lastPublished);
                    }

                    foreach (var pin in customInputPins)
                    {
                        bool known = _customReads.TryGetValue(pin.customId, out int raw);
                        double mapped = 0;
                        bool ok = known && pin.TryMap(raw, out mapped);
                        WriteRow($"C{pin.customId}", pin.type.ToString(), [new Seg(known ? Fmt(raw) : "-")], ValueCell(ok, mapped), pin.topic);
                        if (known) Publish(pin, raw, lastPublished);
                    }

                    WriteSection("OUTPUTS", "MQTT value", "Pin value");
                    foreach (var pin in outputPins)
                    {
                        FlushOutput(pin);
                        bool known = OutputStates.TryGetValue(pin, out var state);
                        Seg[] cell = pin.type == PinType.AnalogOutput ? PwmCell(known, state.Written) : ValueCell(known, state.Written);
                        WriteRow(pin.IsCustom ? $"C{pin.customId}" : $"D{pin.pinNumber}", pin.type.ToString(), [new Seg(known ? Fmt(state.Received) : "-")], cell, pin.topic);
                    }
                }
                token.WaitHandle.WaitOne(100);
            }
        }

        /*
         * @brief Creates the MQTT client, routes incoming messages to outputs and keeps the connection alive.
         * @param cfg Application configuration.
         * @param outputPins Pins driven by MQTT values.
         * @param token Cancellation token stopping the reconnect loop.
         */
        private static void StartMqtt(Config cfg, List<PinMapping> outputPins, CancellationToken token)
        {
            _mqttClient = new MqttClientFactory().CreateMqttClient();
            var client = _mqttClient;

            client.ApplicationMessageReceivedAsync += e =>
            {   
                string topic = e.ApplicationMessage.Topic;
                byte[] payload =BuffersExtensions.ToArray(e.ApplicationMessage.Payload);
                if (TryParsePayload(payload, out double value))
                {
                    foreach (var pin in outputPins.Where(p => p.topic == topic))
                        ApplyOutput(pin, value);
                }
                return Task.CompletedTask;
            };

            var optionsBuilder = new MqttClientOptionsBuilder()
                .WithTcpServer(cfg.mqtt.host, cfg.mqtt.port)
                .WithClientId(cfg.mqtt.clientId);
            if (!string.IsNullOrEmpty(cfg.mqtt.username))
                optionsBuilder.WithCredentials(cfg.mqtt.username, cfg.mqtt.password);
            var options = optionsBuilder.Build();
            var topics = cfg.pins.Select(p => p.topic).Distinct().ToList();

            _ = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (!client.IsConnected)
                        {
                            await client.ConnectAsync(options, token);
                            foreach (var topic in topics)
                                await client.SubscribeAsync(topic, cancellationToken: token);
                        }
                    }
                    catch
                    {
                        // Retry on the next cycle.
                    }
                    try { await Task.Delay(3000, token); } catch (OperationCanceledException) { }
                }
            }, token);
        }

        /*
         * @brief Lists serial ports together with the device names reported by Windows (e.g. "USB-SERIAL CH340 (COM6)").
         * @return Lines to print; empty if the names cannot be read.
         */
        private static List<string> DescribeSerialPorts()
        {
            var lines = new List<string>();
            try
            {
                using var searcher = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%)'");
                foreach (var device in searcher.Get())
                    lines.Add($"  - {device["Name"]}");
            }
            catch
            {
                // Device names are only a hint; ignore any failure.
            }
            if (lines.Count > 0) lines.Insert(0, "Detected devices:");
            return lines;
        }

        /*
         * @brief Prints an error, waits for a key press
         * @param lines Error message lines.
         */
        private static void ExitWithError(params string[] lines)
        {
            try { Console.CursorVisible = true; } catch { }
            Console.ForegroundColor = ConsoleColor.Red;
            foreach (string line in lines) Console.WriteLine(line);
            Console.ResetColor();
            if (!Console.IsInputRedirected)
            {
                Console.WriteLine();
                Console.WriteLine("Press any key to close...");
                Console.ReadKey(true);
            }
            Environment.Exit(-1);
        }

        /*
         * @brief Chooses the configuration file: the argument if given, the only *.sr file in the current folder,
         *        or the one picked from a menu when there are several.
         * @param args Command line arguments (optional config file name).
         * @return Config file path.
         */
        private static string SelectConfigFile(string[] args)
        {
            if (args.Length > 0) return args[0];

            string[] files = Directory.GetFiles(Directory.GetCurrentDirectory(), "*.sr")
                .Select(Path.GetFileName).Where(f => f != null).Select(f => f!)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();

            if (files.Length == 0) return "config.sr";
            if (files.Length == 1) return files[0];

            if (Console.IsInputRedirected)
                return files.Contains("config.sr", StringComparer.OrdinalIgnoreCase) ? "config.sr" : files[0];

            Console.WriteLine("Found several configuration files. Choose one:");
            for (int i = 0; i < files.Length; i++)
                Console.WriteLine($"  {i + 1}. {files[i]}");

            while (true)
            {
                Console.Write($"Press a number (1-{files.Length}): ");
                string? input;
                if (files.Length <= 9)
                {
                    input = Console.ReadKey(true).KeyChar.ToString();
                    Console.WriteLine(input);
                }
                else
                {
                    input = Console.ReadLine();
                }

                if (int.TryParse(input?.Trim(), out int choice) && choice >= 1 && choice <= files.Length)
                {
                    Console.WriteLine();
                    return files[choice - 1];
                }
            }
        }

        /*
         * @brief Entry point: loads config, opens the serial port, starts MQTT and the bridge loop.
         * @param args Optional path to the config file; without it the only *.sr file is used, or a menu is shown.
         */
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) => ExitWithError("Unexpected error:", e.ExceptionObject.ToString() ?? "unknown");

            string configFilename = SelectConfigFile(args);
            if (!File.Exists(configFilename))
            {
                ExitWithError($"Config file {configFilename} not found!");
            }

            Config cfg = null!;
            try
            {
                cfg = FileSystem.ReadFromXmlFile<Config>(configFilename);
            }
            catch (Exception ex)
            {
                ExitWithError($"Cannot read config file {configFilename}:", ex.InnerException?.Message ?? ex.Message);
            }
            var configErrors = cfg.Validate();
            if (configErrors.Count > 0)
            {
                ExitWithError(["Invalid configuration:", .. configErrors.Select(e => $"  - {e}")]);
            }
            if (string.IsNullOrEmpty(cfg.portName) || !SerialPort.GetPortNames().Contains(cfg.portName))
            {
                string available = string.Join(", ", SerialPort.GetPortNames());
                ExitWithError([$"Invalid serial port name {cfg.portName}", $"Available ports: {(available.Length > 0 ? available : "none")}", .. DescribeSerialPorts()]);
            }

            var digitalInputPins = cfg.pins.Where(p => p.type == PinType.DigitalInput).OrderBy(p => p.pinNumber).ToList();
            var analogInputPins = cfg.pins.Where(p => p.type == PinType.AnalogInput).ToList();
            var customInputPins = cfg.pins.Where(p => p.type == PinType.CustomInput).ToList();
            var outputPins = cfg.pins.Where(p => !p.IsInput).ToList();

            _serialPort = new SerialPort(cfg.portName, cfg.baudRate) { DtrEnable = true };
            Console.WriteLine($"Opening serial port {cfg.portName} ... ");

            try
            {
                _serialPort.Open();
                _serialPort.DataReceived += (_, _) =>
                {
                    byte[] buffer = new byte[_serialPort.BytesToRead];
                    int read = _serialPort.BaseStream.Read(buffer, 0, buffer.Length);
                    OnSerialBytes(buffer[..read]);
                };
            }
            catch (Exception ex)
            {
                string hint = ex is UnauthorizedAccessException || ex is IOException
                    ? $"Port {cfg.portName} is probably in use by another program (e.g. Arduino IDE serial monitor or another copy of this app)."
                    : "Check the port name and the cable.";
                ExitWithError("Error while opening serial port...", ex.Message, hint);
            }

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };

            StartMqtt(cfg, outputPins, cts.Token);

            var worker = Task.Factory.StartNew(() =>
            {
                try
                {
                    Handshake(cfg, cts.Token);
                    RunLoop(analogInputPins, digitalInputPins, customInputPins, outputPins, cts.Token);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Worker error: {ex}");
                }
            }, TaskCreationOptions.LongRunning);

            cts.Token.WaitHandle.WaitOne();
            worker.Wait(2000);

            Console.CursorVisible = true;
            Console.WriteLine("Shutting down...");
            try { _mqttClient?.DisconnectAsync().Wait(2000); } catch { }
            _serialPort.Close();
        }
    }
}
