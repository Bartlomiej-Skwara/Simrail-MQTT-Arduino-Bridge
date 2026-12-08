# SimRail MQTT Arduino Bridge

![Console status screen](docs/screenshot.png)

.NET 9 console app connecting [SimRail](https://simrail.eu) (through an in-game MQTT broker) with an Arduino over a serial port. Use it to build a physical cab: buttons, levers, potentiometers, LEDs, gauges.

Free to use, copy and modify, also commercially. Provided "as is", without warranty.

## Requirements

- [.NET 9 Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) (the SDK is needed only to build from source)
- SimRail with the MQTT broker enabled
- An Arduino flashed with `mqtt_simrail_arduino_bridge` (USB connection)

## Quick start

1. Install the Arduino libraries [Bounce2](https://github.com/thomasfredericks/Bounce2) and [Array](https://github.com/janelia-arduino/Array).
2. Open `mqtt_simrail_arduino_bridge` in the Arduino IDE and upload it to the board.
3. Edit `config.sr`: set `portName` (COM port) and the MQTT broker.
4. Run `SimRailMQTTArduinoBridge.exe`.

Which config is loaded:
- `SimRailMQTTArduinoBridge.exe EU07.sr` - the given file.
- One `.sr` file in the folder - that file.
- Several `.sr` files - a menu asks which one to use.

When configuring pins and MQTT topics, follow the conditions described at the [SimRail wiki](https://wiki.simrail.eu/MQTT/fields).

## Supported boards

| Board | Status |
|---|---|
| Arduino Mega 2560 | Supported |
| Arduino UNO R3 | Supported |
| Arduino Nano (classic) | Supported |
| Arduino Pro Mini | Supported |
| Arduino Leonardo | Supported |
| Arduino Micro | Supported |
| Arduino UNO R4, Due, ESP32, ESP8266, RP2040, STM32, ... | Not supported |

Only AVR boards work. Clones with the same MCU should work too. Not every board was tested on real hardware. Digital pins 0 and 1 cannot be used (serial link).

## Configuration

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

The shipped `config.sr` has a commented example of every pin type. Keep `baudRate="115200"`.

### Pin attributes

| Attribute | Applies to | Description |
|---|---|---|
| `pinNumber` | all | Arduino pin. For `AnalogInput` the A-index (`3` = A3). |
| `type` | all | `DigitalInput`, `DigitalOutput`, `AnalogInput`, `AnalogOutput`, `CustomInput`, `CustomOutput`. |
| `topic` | all | MQTT topic. |
| `pull` | `DigitalInput` | `None` (default) or `PullUp` (input is then active-low). |
| `pwmUnit` | `AnalogOutput` | `Raw` (0-255, default) or `Percent` (0-100). |
| `defaultResult` | all | Value used when no rule matches; if empty, nothing is sent. |
| `ruleOrder` | all | `Auto` (default, most specific rule wins) or `Manual` (first match wins). |

Ranges: digital inputs `0`/`1`, analog inputs `0-1023`, PWM `0-255`.

### Rules

| Form | Example | Meaning |
|---|---|---|
| Comparison | `op="==" value="1" result="0"` | Operators `<` `<=` `>` `>=` `==` `!=` (aliases `lt le gt ge eq ne`; `<` must be written `&lt;` in XML). |
| Range | `min="0" max="10" result="1"` | `min <= x < max`; either bound optional. |
| Linear map | `min="0" max="50" resultMin="0" resultMax="100"` | Scales `min..max` to `resultMin..resultMax`, values outside are clamped. |
| Catch-all | `result="0"` | Always matches. |

### Custom inputs and outputs

Values are integers in the range -8192..8191.

```xml
<Pin type="CustomInput" customId="0" args="0x48" pollMs="200" topic="custom/i2c_sensor" />
<Pin type="CustomOutput" customId="1" args="0x20" topic="custom/i2c_actuator" defaultResult="0" />
```

Handlers on the Arduino side are described in [docs/TECHNICAL.md](docs/TECHNICAL.md).

## More

Protocol, rule details and project structure: [docs/TECHNICAL.md](docs/TECHNICAL.md).

Issues and pull requests are welcome. Thanks to [Milek7](https://github.com/Milek7) for designing the serial protocol.
Unofficial project, not affiliated with SimRail or its developers.
