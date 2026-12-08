# Technical notes

Back to [README](../README.md).

## MQTT payload

- Received (SimRail -> bridge): 5-byte binary payload, `0x01` (data type prefix) followed by a 4-byte little-endian IEEE 754 `float`. Other formats and non-finite values are ignored.
- Published (bridge -> SimRail): 4-byte little-endian IEEE 754 `float`, without the `0x01` prefix.

## Arduino serial protocol

Binary protocol at the configured baud rate (default 115200). `0xFF` is the end-of-transmission marker (`EOT`) and never appears in data (bytes are limited to 7 bits where needed).

### PC -> Arduino (commands)

```
[0xFF][command][payload length][payload ...]
```

| Command | Id | Payload | Description |
|---|---|---|---|
| `Noop` | 100 | - | No operation. |
| `Start` | 101 | `version` (currently `3`) | Starts telemetry. |
| `EnableDigitalInput` | 102 | `pin`, `pullUp` (0/1) | Configures a digital input. |
| `EnableDigitalOutput` | 103 | `pin` | Configures a digital output. |
| `EnableAnalogOutput` | 104 | `pin` | Configures a PWM output. |
| `SetDigitalOutput` | 105 | `pin`, `state` (0/1) | Sets a digital output. |
| `SetAnalogOutput` | 106 | `pin`, `high`, `low` | PWM 0-255 as two 7-bit bytes: `high = (v >> 7) & 0x7F`, `low = v & 0x7F`. |
| `EnableCustom` | 107 | `id`, `pollHigh`, `pollLow`, `args...` | Enables a custom channel; poll interval as two 7-bit bytes. |
| `SetCustom` | 108 | `id`, `high`, `low` | Signed 14-bit value (-8192..8191) for a custom output. |

Payload bytes must never be `0xFF`. Command ids must match `COMMAND_ID` in `serial.ino`.

### Arduino -> PC (frames)

```
[0][analogCount][analog values: 2 bytes each][digitalCount][digitalByteCount][packed digital bytes][0xFF]
[1][count]{[id][value: 2 bytes]}*count[0xFF]
```

**Type 0 (telemetry)** - sent periodically:
- Analog reading (0-1023): two 7-bit bytes, `value = (b0 << 7) | b1`.
- Digital values packed 7 per byte, LSB first; `digitalByteCount = (digitalCount + 6) / 7`.
- Expected length (without type byte and `EOT`): `3 + analogCount * 2 + (digitalCount + 6) / 7`.

**Type 1 (custom)** - sent only when a `CustomInput` value changes:
- Entry: `id`, `high`, `low`; value is signed 14-bit: `u = (high << 7) | low`, if `u >= 8192` then `u - 16384`.
- Expected length: `1 + count * 3`.

The PC splits the stream on `0xFF`, validates lengths, discards inconsistent frames and drops the buffer if no delimiter appears in a very long run of data.

## Custom channels

Add handlers in `custom_handlers.ino` (`init`, `read`, `write`) and register them in `customHandlers[]` with the same id as `customId` in the config. Keep handlers short and non-blocking. No .NET changes are needed.

## Rule evaluation

- `ruleOrder="Auto"`: most specific rule wins. Priority: `==`, bounded ranges (narrowest first), lower bounds `>`/`>=` (highest first), upper bounds `<`/`<=` (lowest first), then `!=` and unconditional rules.
- `ruleOrder="Manual"`: first match in file order wins.
- MAP: `t = clamp((x - min) / (max - min), 0, 1)`, `result = resultMin + t * (resultMax - resultMin)`. Clamping applies only when no other rule matches and takes precedence over `defaultResult`.
- Values are sent to the Arduino only when they differ from the last one sent.

## Board notes

- Transport (USART0 or native USB CDC) is selected at compile time; AVR only.
- Serial speed is fixed to 115200 in `usart.ino`.
- On Leonardo / Micro the watchdog is disabled (a reset would drop USB).
- Digital pins 0 and 1 are reserved for the serial link; the bridge rejects them at startup (not for `AnalogInput`, where `pinNumber` is the A-index).

## Project structure

- `dotnet/Program.cs` - entry point, status screen, MQTT and serial handling
- `dotnet/Utils/Enums.cs` - protocol command ids
- `dotnet/Utils/Protocol.cs` - packet builders and frame helpers
- `dotnet/Utils/FileSystem.cs` - file helpers
- `mqtt_simrail_arduino_bridge/` - Arduino firmware
- `.github/workflows/release.yml` - release build, triggered by a `vX.Y.Z[-suffix]` tag