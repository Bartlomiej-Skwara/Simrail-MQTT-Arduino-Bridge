#include <Wire.h>
#include "custom.h"

// USER FILE: add your own sensors / actuators here.
// 1. Declare the functions below and add them to customHandlers[].
// 2. Write the handler functions in the CUSTOM INPUTS / CUSTOM OUTPUTS sections.
// 3. Use the same id as customId in config.sr.
//
// VALUE RANGE: values exchanged with the PC are signed integers in the range -8192..8191 (14 bits).
// Values returned by read functions outside this range are clamped. For wider sensors (e.g. 16-bit)
// scale the reading down in the handler, e.g. return raw / 8;

// ============================== REGISTRATION ==============================
// { id, init, read, write } - use NULL for callbacks a channel does not need.

// Custom inputs
void i2cReadInit(const byte* args, byte argCount);
int16_t i2cReadValue();

// Custom outputs
void i2cWriteInit(const byte* args, byte argCount);
void i2cWriteValue(int16_t value);

const CustomHandler customHandlers[] = {
  // id  init          read          write
  {  0, i2cReadInit,  i2cReadValue, NULL          },  // CustomInput
  {  1, i2cWriteInit, NULL,         i2cWriteValue },  // CustomOutput
};

const CustomHandler* customFindHandler(byte id) {
  for (byte i = 0; i < sizeof(customHandlers) / sizeof(customHandlers[0]); i++)
    if (customHandlers[i].id == id) return &customHandlers[i];
  return NULL;
}






// ============================== CUSTOM INPUTS ==============================

// Id 0: reads one byte from an I2C device; args="0x48" = device address.
static byte i2cReadAddress = 0x48;
void i2cReadInit(const byte* args, byte argCount) {
  Wire.begin();
  if (argCount > 0) i2cReadAddress = args[0];
}
int16_t i2cReadValue() {
  Wire.requestFrom(i2cReadAddress, (byte)1);  // ask the device for 1 byte
  return Wire.read();                         // the received byte (-1 if there is no answer)
}






// ============================== CUSTOM OUTPUTS =============================

// Id 1: writes one byte to an I2C device; args="0x20" = device address.
static byte i2cWriteAddress = 0x20;
void i2cWriteInit(const byte* args, byte argCount) {
  Wire.begin();
  if (argCount > 0) i2cWriteAddress = args[0];
}
void i2cWriteValue(int16_t value) {
  Wire.beginTransmission(i2cWriteAddress);
  Wire.write((byte)value);
  Wire.endTransmission();
}
