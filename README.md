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

- .NET 9 SDK
- An MQTT broker (e.g. Mosquitto) connected to SimRail
- An Arduino running the compatible firmware (`serial.ino`), connected via USB

## Getting started

```
git clone https://github.com/<your-user>/SimRailMQTTArduinoBridge.git
cd SimRailMQTTArduinoBridge
# edit config.sr (COM port, MQTT host, pins)
dotnet run
```

## Configuration (`config.sr`)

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
| `<` (`&lt;`) | `lt` | `x < value` |
| `<=` (`&lt;=`) | `le` | `x <= value` |
| `>` (`&gt;`) | `gt` | `x > value` |
| `>=` (`&gt;=`) | `ge` | `x >= value` |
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

## MQTT payload format

SimRail topics carry 5-byte binary payloads: byte `0x01` followed by a 4-byte little-endian IEEE 754 `float`. Payloads in any other format (or with a non-finite value) are ignored. Values published by the bridge use the same format (the float payload built by the bridge).

## Arduino serial protocol

The link uses a binary protocol at the configured baud rate (default 115200). `0xFF` is the end-of-transmission marker (`EOT`) and **never** appears in the data: bytes are limited to 7 bits where needed.

### PC -> Arduino (commands)

Packet layout:

```
[0xFF][1][2][3][command][payload length][payload ...]
```

| Command | Id | Payload | Description |
|---|---|---|---|
| `Noop` | 100 | - | No operation. |
| `Start` | 101 | `version` (currently `1`) | Starts telemetry streaming. Sent after all pins are configured. |
| `EnableDigitalInput` | 102 | `pin`, `pullUp` (0/1) | Configures a digital input, optionally with the pull-up. |
| `EnableDigitalOutput` | 103 | `pin` | Configures a digital output. |
| `EnableAnalogOutput` | 104 | `pin` | Configures a PWM output. |
| `SetDigitalOutput` | 105 | `pin`, `state` (0/1) | Sets a digital output LOW / HIGH. |
| `SetAnalogOutput` | 106 | `pin`, `high`, `low` | Sets PWM `0-255`, sent as two 7-bit bytes: `high = (v >> 7) & 0x7F`, `low = v & 0x7F`. |

Payload bytes must never be `0xFF`, so that the marker stays unambiguous.

### Arduino -> PC (telemetry frames)

The Arduino periodically sends a frame terminated by `0xFF`:

```
[analogCount][analog values: 2 bytes each][digitalCount][digitalByteCount][packed digital bytes][0xFF]
```

- `analogCount` - number of analog readings.
- Each analog reading (`0-1023`) is two 7-bit bytes: `value = (b0 << 7) | b1`.
- `digitalCount` - number of digital readings.
- `digitalByteCount` - number of bytes holding them, `(digitalCount + 6) / 7`.
- Digital values are packed **7 per byte, LSB first** (bit 7 is never used, so `0xFF` cannot appear).

Expected frame length (without `EOT`): `3 + analogCount * 2 + (digitalCount + 6) / 7`.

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
