namespace SimRailMQTTArduinoBridge.Utils
{
    /*
     * @brief Serial protocol helpers: packet builders (PC -> Arduino) and frame decoding helpers (Arduino -> PC).
     */
    public static class Protocol
    {
        public const byte EOT = 0xFF;
        public const byte ProtocolVersion = 3;

        /// <summary>First byte of an Arduino -> PC frame: pin telemetry.</summary>
        public const byte FrameTelemetry = 0;
        /// <summary>First byte of an Arduino -> PC frame: values of custom inputs.</summary>
        public const byte FrameCustom = 1;
        /// <summary>Size of one custom value entry in a custom frame: id + 2 bytes of a 14-bit value.</summary>
        public const int CustomEntryLength = 3;
        /// <summary>Range of custom values (signed 14-bit).</summary>
        public const int CustomMin = -8192;
        public const int CustomMax = 8191;

        /*
         * @brief Encodes a signed 14-bit integer (-8192..8191, clamped) as 2 bytes of 7 bits (MSB first, so 0xFF never appears).
         * @param value Value to encode.
         * @return 2 bytes.
         */
        public static byte[] PackInt14(int value)
        {
            int u = Math.Clamp(value, CustomMin, CustomMax) & 0x3FFF;
            return [(byte)((u >> 7) & 0x7F), (byte)(u & 0x7F)];
        }

        /*
         * @brief Decodes a signed 14-bit integer encoded by PackInt14.
         * @param source Buffer containing the 2 bytes.
         * @param offset Index of the first byte.
         * @return Decoded value.
         */
        public static int UnpackInt14(IReadOnlyList<byte> source, int offset)
        {
            int u = ((source[offset] & 0x7F) << 7) | (source[offset + 1] & 0x7F);
            return u >= 8192 ? u - 16384 : u;
        }

        /*
         * @brief Unpacks booleans packed 7 per byte (LSB first, so 0xFF never appears in data).
         * @param sourceBuffer Buffer containing packed bits.
         * @param bufferOffset Index of the first packed byte.
         * @param boolCount Number of booleans to read.
         * @return Array of unpacked booleans.
         */
        public static bool[] UnpackBytesToBools(IReadOnlyList<byte> sourceBuffer, int bufferOffset, int boolCount)
        {
            bool[] destBools = new bool[boolCount];

            for (int i = 0; i < boolCount; i++)
            {
                byte currentByte = sourceBuffer[bufferOffset + (i / 7)];
                destBools[i] = (currentByte & (1 << (i % 7))) != 0;
            }

            return destBools;
        }

        /*
         * @brief Builds an MQTT payload in the SimRail format: prefix 0x01 followed by a 4-byte float.
         * @param value Value to send.
         * @return 5-byte payload.
         */
        public static byte[] BuildMqttFloatPayload(float value)
        {
            byte[] payload = new byte[4];
            BitConverter.GetBytes(value).CopyTo(payload, 0);
            return payload;
        }

        /*
         * @brief Computes the expected
         *        Frame layout: [analogCount][analog * 2 bytes][digitalCount][digitalByteCount][digital bytes].
         * @param analogCount Number of analog readings.
         * @param digitalCount Number of digital readings.
         * @return Expected frame length in bytes.
         */
        public static int ExpectedFrameLength(int analogCount, int digitalCount) =>
            3 + analogCount * 2 + (digitalCount + 6) / 7;

        /*
         * @brief Builds a packet: EOT, command, payload length, payload.
         * @param command Command identifier.
         * @param payload Payload bytes (must not contain 0xFF).
         * @return Packet ready to be written to the serial port.
         */
        static byte[] BuildPacket(Enums.CommandId command, params byte[] payload)
        {
            byte[] packet = new byte[3 + payload.Length];
            packet[0] = EOT;
            packet[1] = (byte)command;
            packet[2] = (byte)payload.Length;
            payload.CopyTo(packet, 3);
            return packet;
        }

        /*
         * @brief Builds the start command carrying the protocol version (3).
         * @return Packet bytes.
         */
        public static byte[] Start() => BuildPacket(Enums.CommandId.Start, ProtocolVersion);

        /*
         * @brief Builds a command enabling a custom channel handled by the Arduino sketch.
         * @param customId Channel id (0-254).
         * @param pollMs Polling interval in ms for inputs (0 for outputs), 0-16383, sent as two 7-bit bytes.
         * @param args Init bytes passed to the handler (each 0-254).
         * @return Packet bytes.
         */
        public static byte[] EnableCustom(int customId, int pollMs, byte[] args)
        {
            pollMs = Math.Clamp(pollMs, 0, 16383);
            byte[] payload = new byte[3 + args.Length];
            payload[0] = (byte)customId;
            payload[1] = (byte)((pollMs >> 7) & 0x7F);
            payload[2] = (byte)(pollMs & 0x7F);
            args.CopyTo(payload, 3);
            return BuildPacket(Enums.CommandId.EnableCustom, payload);
        }

        /*
         * @brief Builds a command delivering a value to a custom output handler.
         * @param customId Channel id (0-254).
         * @param value Signed 14-bit value (-8192..8191, clamped).
         * @return Packet bytes.
         */
        public static byte[] SetCustom(int customId, int value) =>
            BuildPacket(Enums.CommandId.SetCustom, [(byte)customId, .. PackInt14(value)]);

        /*
         * @brief Builds a command configuring a digital pin.
         * @param pinNumber Arduino pin number.
         * @param isInput True for input, false for output.
         * @param pullUp True to enable the internal pull-up (inputs only).
         * @return Packet bytes.
         */
        public static byte[] EnableDigitalPin(int pinNumber, bool isInput, bool pullUp = false) =>
            isInput
                ? BuildPacket(Enums.CommandId.EnableDigitalInput, (byte)pinNumber, (byte)(pullUp ? 1 : 0))
                : BuildPacket(Enums.CommandId.EnableDigitalOutput, (byte)pinNumber);

        /*
         * @brief Builds a command configuring a PWM (analog output) pin.
         * @param pinNumber Arduino pin number.
         * @return Packet bytes.
         */
        public static byte[] EnableAnalogOutput(int pinNumber) =>
            BuildPacket(Enums.CommandId.EnableAnalogOutput, (byte)pinNumber);

        /*
         * @brief Builds a command setting a digital output state.
         * @param pinNumber Arduino pin number.
         * @param value True for HIGH, false for LOW.
         * @return Packet bytes.
         */
        public static byte[] SetDigitalOutput(int pinNumber, bool value) =>
            BuildPacket(Enums.CommandId.SetDigitalOutput, (byte)pinNumber, (byte)(value ? 1 : 0));

        /*
         * @brief Builds a command setting a PWM value, sent as two 7-bit bytes to avoid 0xFF.
         * @param pinNumber Arduino pin number.
         * @param value PWM value, clamped to 0-255.
         * @return Packet bytes.
         */
        public static byte[] SetAnalogOutput(int pinNumber, int value)
        {
            value = Math.Clamp(value, 0, 255);
            return BuildPacket(Enums.CommandId.SetAnalogOutput, (byte)pinNumber, (byte)((value >> 7) & 0x7F), (byte)(value & 0x7F));
        }
    }
}
