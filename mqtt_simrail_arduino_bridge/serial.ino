#define EOT 0xFF
#define PROTOCOL_VERSION 3

bool isRunning;

enum COMMAND_ID : byte {
  NOOP = 100,
  START,
  ENABLE_DIGITAL_INPUT,
  ENABLE_DIGITAL_OUTPUT,
  ENABLE_ANALOG_OUTPUT,
  SET_DIGITAL_OUTPUT,
  SET_ANALOG_OUTPUT,
  ENABLE_CUSTOM,
  SET_CUSTOM,
};

bool serialWrite() {
  if (!isRunning)
    return false;


  const int FRAME_OVERHEAD = 5;  // frameType + analogCount + digitalCount + digitalByteCount + EOT
  int digitalBytes = (digitalInputsCounter + 6) / 7;
  int bufSize = FRAME_OVERHEAD + NUM_ANALOG_INPUTS * 2 + digitalBytes;
  byte buf[bufSize];

  int index = 0;
  buf[index++] = FRAME_TELEMETRY;
  buf[index++] = NUM_ANALOG_INPUTS;

  for (int i = 0; i < NUM_ANALOG_INPUTS; i++) {
    int reading = analogRead(A0 + i);
    buf[index++] = (reading >> 7) & 0x7F;
    buf[index++] = reading & 0x7F;
  }
  buf[index++] = (byte)digitalInputsCounter;
  buf[index++] = (byte)digitalBytes;
  packBoolsToBytes(digitalInputStates, digitalInputsCounter, buf, index);
  index += digitalBytes;
  buf[index++] = EOT;

  if (!usartTransmitPacket(buf, sizeof(buf)))
    return false;

  return true;
}

bool serialRead() {
  bool processed = false;
  byte buf[64];

  while (usartGetPacket(buf, sizeof(buf))) {
    processed = true;
    processPacket(buf);
  }

  return processed;
}

void packBoolsToBytes(const bool* sourceBools, size_t boolCount, byte* destBuffer, size_t bufferOffset) {
  size_t bytesNeeded = (boolCount + 6) / 7;  // 7 bits per byte, so that 0xFF (EOT) never appears in data

  for (size_t i = 0; i < bytesNeeded; i++) {
    byte currentByte = 0;
    for (size_t bit = 0; bit < 7; bit++) {
      size_t boolIndex = i * 7 + bit;

      if (boolIndex >= boolCount) {
        break;
      }

      if (sourceBools[boolIndex]) {
        currentByte |= (1 << bit);
      }
    }
    destBuffer[bufferOffset + i] = currentByte;
  }
}

void processPacket(byte* packet) {
  byte command = packet[0];

  if (command == NOOP) {

  } else if (command == START) {
    byte protocolVersion = packet[2];
    if (protocolVersion == PROTOCOL_VERSION) {
      isRunning = true;

      int j = 0;
      for (int i = 0; i < NUM_DIGITAL_PINS; i++) {
        if (digitalInputs[i] == NULL) {
          continue;
        }
        j++;
      }
      digitalInputStates = new bool[j];
    }
  } else if (command == ENABLE_DIGITAL_INPUT) {
    int portNumber = packet[2];
    if (portNumber >= 2 && portNumber < NUM_DIGITAL_PINS && digitalInputs[portNumber] == NULL) {
      Bounce* bounce = new Bounce();
      bounce->attach(portNumber, (packet[1] >= 2 && packet[3]) ? INPUT_PULLUP : INPUT);
      bounce->interval(25);
      digitalInputs[portNumber] = bounce;
    }
  } else if (command == ENABLE_DIGITAL_OUTPUT || command == ENABLE_ANALOG_OUTPUT) {
    int portNumber = packet[2];
    if (portNumber >= 2 && portNumber < NUM_DIGITAL_PINS && digitalInputs[portNumber] == NULL) {
      pinMode(portNumber, OUTPUT);
    }
  } else if (command == SET_DIGITAL_OUTPUT) {
    int portNumber = packet[2];
    if (portNumber >= 2 && portNumber < NUM_DIGITAL_PINS && digitalInputs[portNumber] == NULL) {
      digitalWrite(portNumber, packet[3] ? HIGH : LOW);
    }
  } else if (command == ENABLE_CUSTOM) {
    customEnable(packet + 2, packet[1]);
  } else if (command == SET_CUSTOM) {
    customSet(packet + 2, packet[1]);
  } else if (command == SET_ANALOG_OUTPUT) {
    int portNumber = packet[2];
    if (portNumber >= 2 && portNumber < NUM_DIGITAL_PINS && digitalInputs[portNumber] == NULL) {
      int value = ((packet[3] & 0x7F) << 7) | (packet[4] & 0x7F);
      analogWrite(portNumber, constrain(value, 0, 255));
    }
  }
}
