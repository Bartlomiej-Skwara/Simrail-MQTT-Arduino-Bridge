<h1 align="center">SimRail MQTT Arduino Bridge</h1>

<p align="center">
  <img src="docs/screenshot.png" alt="Console status screen of SimRail MQTT Arduino Bridge" width="800">
</p>

A lightweight .NET 9 console application that connects the [SimRail](https://simrail.eu) train simulator, through an MQTT broker, with an Arduino board over a serial (COM) port.
Use it to build your own physical cab: buttons, levers, potentiometers, LEDs, gauges and more.

> ## Free for everyone
> **Take it and use it as much as you like - it is completely free.**
> Use it, copy it, modify it, build on it, in private or commercial projects. No fees, no strings attached.
> The software is provided "as is", without warranty of any kind.

## Features

- Two-way bridge: MQTT <-> Arduino serial connection
- Pin types: `DigitalInput`, `DigitalOutput`, `AnalogInput`, `AnalogOutput` (PWM)
- Optional internal pull-up for digital inputs
- Flexible value mapping with rules (comparison operators, ranges, linear scaling with clamping)
- Default value per pin (`defaultResult`)
- Live console status table (see the screenshot above)
- Whole setup described in a single XML file (`config.sr`), no recompilation needed
- No per-vehicle microcontroller programming: the Arduino is flashed once with the generic firmware, and the complete input/output configuration for any vehicle lives in one XML file, so you can build a cab for each vehicle just by swapping the config

## How it works

1. The app reads `config.sr` and opens the configured serial port.
2. It configures the Arduino pins and sends the `Start` command.
3. It connects to the MQTT broker and subscribes to the topics of the configured pins.
4. Values received for output pins (e.g. `physics_output_traxx_e186/velocity`) are transformed by the rules and sent to the Arduino.
5. Pin readings reported by the Arduino (e.g. `physics_input_general/horn_signal`) are transformed and published to MQTT, only when the mapped value changes.

## Requirements

- [.NET 9 Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) (to run the released `.exe`; the .NET 9 SDK is needed only to build from source)
- SimRail with MQTT broker enabled in config
- An Arduino running the compatible firmware (`mqtt_simrail_arduino_bridge.ino`), connected via USB

## Supported Arduino boards

The firmware talks to the PC either through the hardware USART0 (Uno, Nano, Mega - via the USB-serial chip of the board) or through native USB CDC (Leonardo, Micro). The transport is picked automatically at compile time, so the same sketch builds for every board below. Only AVR boards are supported.

| Board | MCU | PC link | Analog inputs | Status |
|---|---|---|---|---|
| Arduino Mega 2560 | ATmega2560 | USART0 via USB-serial chip | 16 (A0-A15) | Supported |
| Arduino Uno (R3) | ATmega328P | USART0 via USB-serial chip | 6 (A0-A5) | Supported |
| Arduino Nano (classic) | ATmega328P | USART0 via USB-serial chip | 8 (A0-A7) | Supported |
| Arduino Pro Mini | ATmega328P | USART0 via external USB-serial adapter | 6-8 (depends on version) | Supported |
| Arduino Leonardo | ATmega32U4 | Native USB CDC | 12 (A0-A11) | Supported |
| Arduino Micro | ATmega32U4 | Native USB CDC | 12 (A0-A11) | Supported |
| Arduino Due, ESP32, ESP8266, RP2040, STM32, ... | non-AVR | - | - | Not supported (firmware uses AVR registers) |

Compatible clones using the same MCUs should work as well. All boards are supported by design of the code; hardware tests were not done for every board.

Notes:
- The serial speed is fixed to 115200 in `usart.ino`; keep `baudRate="115200"` in `config.sr` (USB CDC on Leonardo / Micro ignores it).
- On Leonardo / Micro the watchdog is disabled, because a watchdog reset would drop the USB connection.
- Digital pins 0 and 1 are NOT available. They are used by the USART serial link (RX/TX) on Uno, Nano, Mega and Pro Mini, and reading or writing them would break the communication. The bridge rejects such a configuration at startup (this does not apply to `AnalogInput`, whose `pinNumber` is the A-index, e.g. `3` = A3). For uniformity the same restriction applies to Leonardo / Micro.
- Number of analog inputs and digital pins depends on the board (e.g. Uno/Nano: 6 / 8 analog inputs, Mega: 16).
- Not verified on real hardware for every board listed.

### Required libraries

Install them in the Arduino IDE (Library Manager) before compiling. The requirements are the same for every supported board (Mega 2560, Uno, Nano, Pro Mini, Leonardo, Micro):

| Library | Used for |
|---|---|
| [Bounce2](https://github.com/thomasfredericks/Bounce2) | Debouncing digital inputs |
| [Array](https://github.com/janelia-arduino/Array) | Fixed-size packet queue |

`avr/sleep.h`, `avr/wdt.h` and `util/setbaud.h` are part of the Arduino AVR core, so nothing else needs to be installed.

## Configuration (`config.sr`)

Configuration files use the `.sr` extension. Which one is loaded:

- `SimRailMQTTArduinoBridge.exe EU07.sr` - the file given as the argument.
- `SimRailMQTTArduinoBridge.exe` with exactly one `.sr` file in the folder - that file is used.
- `SimRailMQTTArduinoBridge.exe` with several `.sr` files in the folder - a menu is shown; press the number of the file to use.

```xml
<Config portName="COM6" baudRate="115200">
  <mqtt host="localhost" port="1883" username="" password="" clientId="simrail-arduino-bridge" />
  <pins>
	<Pin pinNumber="4" type="DigitalInput" pull="PullUp" topic="physics_input_general/horn_signal">
	  <Rule op="==" value="1" result="0" />
	  <Rule op="==" value="0" result="1" />
	</Pin>

	<Pin pinNumber="13" type="AnalogOutput" pwmUnit="Percent" topic="physics_output_traxx_e186/velocity" defaultResult="0">
	  <Rule min="0" max="50" resultMin="0" resultMax="100" />
	</Pin>
  </pins>
</Config>
```

The shipped `config.sr` contains a commented example of every pin type.

### Pin attributes

| Attribute | Applies to | Description |
|---|---|---|
| `pinNumber` | all | Arduino pin number. For `AnalogInput` it is the A-index (`3` = A3). |
| `type` | all | `DigitalInput`, `DigitalOutput`, `AnalogInput`, `AnalogOutput`. |
| `topic` | all | MQTT topic. |
| `pull` | `DigitalInput` | `None` (default) or `PullUp` (internal pull-up; the input is then active-low). |
| `pwmUnit` | `AnalogOutput` | `Raw` (default, results are PWM 0-255) or `Percent` (results are 0-100 %). |
| `defaultResult` | all | Value used when no rule matches. If empty, nothing is published / written in that case. |
| `ruleOrder` | all | `Auto` (default) or `Manual`, see below. |

Value ranges: digital inputs read `0` / `1`, analog inputs read the raw ADC value `0-1023`, PWM output is limited to `0-255`.

### Rules

Every `<Rule>` translates an input value `x` into a result. A rule has **one** of these forms:

**1. Comparison: `op` + `value` -> `result`**

| Operator | Alias | Matches when |
|---|---|---|
| `<`  | `lt` | `x < value` |
| `<=` | `le` | `x <= value` |
| `>`  | `gt` | `x > value` |
| `>=` | `ge` | `x >= value` |
| `==` | `eq` | `x == value` |
| `!=` | `ne` | `x != value` |

The result is the constant `result`. In XML attributes `<` must be escaped as `&lt;`; the word aliases avoid that.

**2. Range: `min` / `max` -> `result`**

Matches when `min <= x < max` (`min` inclusive, `max` exclusive). Either bound may be omitted (open range). The result is the constant `result`.

**3. Range with linear mapping (MAP): `min` / `max` + `resultMin` / `resultMax`**

The input range `min..max` (both ends **inclusive**) is scaled linearly to `resultMin..resultMax`:

```
t      = (x - min) / (max - min)        // clamped to 0..1
result = resultMin + t * (resultMax - resultMin)
```

Example: `min="0" max="50" resultMin="0" resultMax="100"` gives `25 -> 50`, `50 -> 100`.

**Clamp.** MAP rules never extrapolate. A value outside `min..max` is clamped to the nearest edge of the closest MAP rule:

- `x < min` -> `resultMin`
- `x > max` -> `resultMax`

So with the example above `-20 -> 0` and `80 -> 100`. Clamping is applied only when no other rule matches the value, and it takes precedence over `defaultResult`. `resultMin` may be greater than `resultMax` to invert the scale. MAP requires numeric `min < max`.

**4. Rule without conditions** always matches and returns `result` (a catch-all).

### Rule order

- `ruleOrder="Auto"` (default): the most specific rule wins regardless of its position in the file. Priority: `==`, then bounded ranges (narrowest first), then lower bounds `>`/`>=` (highest bound first), then upper bounds `<`/`<=` (lowest bound first), then `!=` and unconditional rules. This is why a list of `> 100`, `> 200`, `> 300` thresholds works in any order: for `x = 350` the `> 300` rule wins.
- `ruleOrder="Manual"`: the first matching rule in file order wins.

If nothing matches (and no MAP clamp applies), `defaultResult` is used; if it is not set, the value is skipped.

### Pin types in detail

- **DigitalInput** - the pin is read as `0`/`1`, mapped by the rules and published on change. With `pull="PullUp"` a pressed button reads `0`, so invert it with two `==` rules.
- **AnalogInput** - raw `0-1023` reading, mapped by the rules (typically thresholds or MAP) and published on change. Mapping into discrete positions also filters ADC noise.
- **DigitalOutput** - the value received from MQTT is mapped; a non-zero result sets the pin HIGH, zero sets it LOW.
- **AnalogOutput** - the value received from MQTT is mapped, converted from `pwmUnit` to PWM (`Percent`: `result * 255 / 100`), rounded and clamped to `0-255`. The pin must support PWM.

The bridge only sends a value to the Arduino when it differs from the last one sent, so a fast MQTT stream does not flood the serial link.

## Custom inputs and outputs

Values are always `int` in the range **-8192..8191** (signed 14-bit; out-of-range values are clamped). For wider sensors scale the value in the Arduino handler or with rules.

```xml
<Pin type="CustomInput" customId="0" args="0x48" pollMs="200" topic="custom/i2c_sensor" />
<Pin type="CustomOutput" customId="1" args="0x20" topic="custom/i2c_actuator" defaultResult="0" />
```

On the Arduino, add handlers in `custom_handlers.ino` (`init`, `read`, `write`) and register them in `customHandlers[]` with the same id. Examples: a one-line I2C read (id 0) and write (id 1). Keep handlers short and non-blocking. No .NET changes are needed.

## MQTT payload format

SimRail topics carry 5-byte binary payloads: byte `0x01` followed by a 4-byte little-endian IEEE 754 `float`. Payloads in any other format (or with a non-finite value) are ignored. Values published by the bridge use the same format (the float payload built by the bridge).

## Arduino serial protocol

The link uses a binary protocol at the configured baud rate (default 115200). `0xFF` is the end-of-transmission marker (`EOT`) and **never** appears in the data: bytes are limited to 7 bits where needed.

### PC -> Arduino (commands)

Packet layout:

```
[0xFF][command][payload length][payload ...]
```

| Command | Id | Payload | Description |
|---|---|---|---|
| `Noop` | 100 | - | No operation. |
| `Start` | 101 | `version` (currently `3`) | Starts telemetry. |
| `EnableDigitalInput` | 102 | `pin`, `pullUp` (0/1) | Configures a digital input, optionally with the pull-up. |
| `EnableDigitalOutput` | 103 | `pin` | Configures a digital output. |
| `EnableAnalogOutput` | 104 | `pin` | Configures a PWM output. |
| `SetDigitalOutput` | 105 | `pin`, `state` (0/1) | Sets a digital output LOW / HIGH. |
| `SetAnalogOutput` | 106 | `pin`, `high`, `low` | Sets PWM `0-255`, sent as two 7-bit bytes: `high = (v >> 7) & 0x7F`, `low = v & 0x7F`. |
| `EnableCustom` | 107 | `id`, `pollHigh`, `pollLow`, `args...` | Enables a custom channel; poll interval as two 7-bit bytes. |
| `SetCustom` | 108 | `id`, `high`, `low` | Sends a signed 14-bit value (-8192..8191) to a custom output, as two 7-bit bytes. |

Payload bytes must never be `0xFF`, so that the marker stays unambiguous.

### Arduino -> PC (telemetry frames)

The Arduino sends frames terminated by `0xFF`. The first byte is the frame type:

```
[0][analogCount][analog values: 2 bytes each][digitalCount][digitalByteCount][packed digital bytes][0xFF]
[1][count]{[id][value: 2 bytes]}*count[0xFF]
```

**Telemetry frame (type 0)** - sent periodically, carries all analog and digital pin readings:

- `analogCount` - number of analog readings.
- Each analog reading (`0-1023`) is two 7-bit bytes: `value = (b0 << 7) | b1`.
- `digitalCount` - number of digital readings.
- `digitalByteCount` - number of bytes holding them, `(digitalCount + 6) / 7`.
- Digital values are packed **7 per byte, LSB first** (bit 7 is never used, so `0xFF` cannot appear).

Expected frame length (without the type byte and `EOT`): `3 + analogCount * 2 + (digitalCount + 6) / 7`.

**Custom frame (type 1)** - sent only when a `CustomInput` value changes, carries the new values of one or more channels:

- `count` - number of entries in the frame.
- Each entry is 3 bytes: `id` (the `customId` from the config) and the value `high`, `low`.
- The value is a signed 14-bit integer (**-8192..8191**) sent as two 7-bit bytes: `u = (high << 7) | low`, and if `u >= 8192` the value is `u - 16384`.
- Each channel is read by the Arduino at its `pollMs` interval; unchanged values are not sent.

Expected frame length (without the type byte and `EOT`): `1 + count * 3`.

The PC splits the incoming stream on `0xFF`, validates the length against the declared counts, discards inconsistent frames and drops the buffer if no delimiter shows up in a very long run of data. The command ids must match `COMMAND_ID` in the Arduino firmware (`serial.ino`).

## Project structure

- `Program.cs` - entry point, status screen, MQTT and serial handling
- `Utils/Config.cs` - XML configuration model and rule engine
- `Utils/Enums.cs` - protocol command ids
- `Utils/Protocol.cs` - serial packet builders and frame helpers
- `Utils/FileSystem.cs` - file helpers
- `config.sr` - example configuration

## Contributing

Issues and pull requests are welcome.

## License

Free to use by everyone, without restrictions.

## Acknowledgements

Special thanks to [Milek7](https://github.com/Milek7) for designing the Arduino serial communication protocol used by this project.

## Disclaimer

Unofficial project, not affiliated with SimRail or its developers.
