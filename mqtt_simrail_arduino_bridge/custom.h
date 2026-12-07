#pragma once
#include <Arduino.h>

// Handler of a custom channel. The channel id must match customId in config.sr.
// init  - called once after the PC sends EnableCustom (args = bytes from the "args" attribute), may be NULL
// read  - CustomInput: return the current value (-8192..8191), may be NULL
// write - CustomOutput: called with the value received from the PC (-8192..8191), may be NULL
struct CustomHandler {
  byte id;
  void (*init)(const byte* args, byte argCount);
  int16_t (*read)();
  void (*write)(int16_t value);
};

// Implemented in custom_handlers.ino
const CustomHandler* customFindHandler(byte id);

// Engine internals (used by custom_engine.ino)
#define MAX_CUSTOM_CHANNELS 8
#define FRAME_TELEMETRY 0
#define FRAME_CUSTOM 1
#define CUSTOM_EOT 0xFF

struct CustomChannel {
  byte id;
  const CustomHandler* handler;
  unsigned int pollMs;  // 0 = output only
  unsigned long lastPoll;
  int16_t lastValue;
  bool hasValue;
};

extern bool isRunning;
