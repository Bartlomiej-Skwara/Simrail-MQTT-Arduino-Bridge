#include "custom.h"

// Generic custom channel engine - normally no need to edit. Handlers live in custom_handlers.ino.
// Types and constants are in custom.h.


CustomChannel customChannels[MAX_CUSTOM_CHANNELS];
byte customChannelCount = 0;

CustomChannel* customFindChannel(byte id) {
  for (byte i = 0; i < customChannelCount; i++)
	if (customChannels[i].id == id) return &customChannels[i];
  return NULL;
}

// payload: [id][pollHi][pollLo][args...]
void customEnable(const byte* payload, byte len) {
  if (len < 3) return;
  const CustomHandler* handler = customFindHandler(payload[0]);
  if (handler == NULL) return;
  CustomChannel* ch = customFindChannel(payload[0]);
  if (ch == NULL) {
	if (customChannelCount >= MAX_CUSTOM_CHANNELS) return;
	ch = &customChannels[customChannelCount++];
  }
  ch->id = payload[0];
  ch->handler = handler;
  ch->pollMs = ((payload[1] & 0x7F) << 7) | (payload[2] & 0x7F);
  ch->lastPoll = millis();
  ch->hasValue = false;
  if (handler->init) handler->init(payload + 3, len - 3);
}

// payload: [id][2 bytes: signed 14-bit value, 7 bits each, MSB first]
void customSet(const byte* payload, byte len) {
  if (len < 3) return;
  CustomChannel* ch = customFindChannel(payload[0]);
  if (ch == NULL || ch->handler->write == NULL) return;
  int16_t v = ((payload[1] & 0x7F) << 7) | (payload[2] & 0x7F);
  if (v >= 8192) v -= 16384;  // sign extension of the 14-bit value
  ch->handler->write(v);
}

// Polls due inputs and sends changed values: [FRAME_CUSTOM][count]{[id][2 bytes 14-bit value]}[EOT]
void customUpdate() {
  if (!isRunning) return;
  byte buf[2 + MAX_CUSTOM_CHANNELS * 3 + 1];
  byte count = 0, index = 2;
  unsigned long now = millis();

  for (byte i = 0; i < customChannelCount; i++) {
    CustomChannel* ch = &customChannels[i];
    if (ch->pollMs == 0 || ch->handler->read == NULL || now - ch->lastPoll < ch->pollMs) continue;
    ch->lastPoll = now;
    int16_t value = ch->handler->read();
    if (value < -8192) value = -8192;
    if (value > 8191) value = 8191;
    if (ch->hasValue && value == ch->lastValue) continue;
    ch->lastValue = value;
    ch->hasValue = true;
    uint16_t v = (uint16_t)value & 0x3FFF;
    buf[index++] = ch->id;
    buf[index++] = (v >> 7) & 0x7F;
    buf[index++] = v & 0x7F;
    count++;
  }
  if (count == 0) return;
  buf[0] = FRAME_CUSTOM;
  buf[1] = count;
  buf[index++] = CUSTOM_EOT;
  if (!usartTransmitPacket(buf, index)) {
    // The serial transmitter was busy: forget the sent values so they are read and sent again.
    for (byte i = 0; i < customChannelCount; i++) customChannels[i].hasValue = false;
  }
}
