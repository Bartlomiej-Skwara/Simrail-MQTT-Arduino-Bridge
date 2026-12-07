#include <Array.h>

// Transport selection:
//  - USBCON defined (Leonardo, Micro - ATmega32U4): the PC link is USB CDC, accessed through the Serial object (polled).
//  - otherwise (Uno, Nano, Mega): hardware USART0, interrupt driven.
#if defined(USBCON)
#define USE_USB_CDC
#endif

// ATmega328P (Uno, Nano, Pro Mini) names the USART vectors without the "0" (USART_RX_vect, USART_UDRE_vect).
// Map them to the names used below (ATmega2560 / Mega); the UDR0 / UCSR0x registers are named identically.
#if defined(USART_RX_vect) && !defined(USART0_RX_vect)
#define USART0_RX_vect USART_RX_vect
#endif
#if defined(USART_UDRE_vect) && !defined(USART0_UDRE_vect)
#define USART0_UDRE_vect USART_UDRE_vect
#endif

void initUsart() {
#if defined(USE_USB_CDC)
  Serial.begin(115200);  // baud rate is ignored by USB CDC
#else
#define BAUD 115200
#include <util/setbaud.h>
  UBRR0 = UBRR_VALUE;
#if USE_2X
  UCSR0A = (1 << U2X0);
#else
  UCSR0A = 0;
#endif
  UCSR0B = (1 << RXCIE0) | (1 << RXEN0) | (1 << TXEN0);
  UCSR0C = (1 << UCSZ01) | (1 << UCSZ00);
#endif
}

enum RxState : byte {
  AWAITING_EOT = 0,
  READING_HEADER,
  READING_DATA
};

#define SLOT_COUNT 4

byte rxBuf[64 * SLOT_COUNT];
byte rxSlots;

RxState rxState;
byte rxPos;
byte rxLen;
byte rxSlot;
Array<byte, SLOT_COUNT> packetQueue;

byte txBuf[64];
byte txPos;
byte txLen;

byte nextFreeSlot() {
  for (byte i = 0; i < SLOT_COUNT; i++)
    if (!(rxSlots & (1 << i)))
      return i;
  return 0xFF;
}

// Receive state machine, fed one byte at a time (from the RX interrupt or from polling the USB Serial).
void rxByte(byte data) {
  if (data == 0xFF) {
    if (packetQueue.size() < SLOT_COUNT) {
      rxSlot = nextFreeSlot();
      rxState = READING_HEADER;
      rxPos = 0;
    }
  } else if (rxState == READING_HEADER) {
    rxBuf[rxSlot * 64 + rxPos++] = data;
    if (rxPos == 2) {  // header: command, payload length
      rxLen = data + 2;
      if (rxLen == 2) {  // no payload
        rxState = AWAITING_EOT;
        rxSlots |= (1 << rxSlot);
        packetQueue.push_back(rxSlot);
        sleep_disable();
      } else if (rxLen > 64)  // invalid len
        rxState = AWAITING_EOT;
      else
        rxState = READING_DATA;
    }
  } else if (rxState == READING_DATA) {
    rxBuf[rxSlot * 64 + rxPos++] = data;
    if (rxPos == rxLen) {
      rxState = AWAITING_EOT;
      rxSlots |= (1 << rxSlot);
      packetQueue.push_back(rxSlot);
      sleep_disable();
    }
  }
}

#if !defined(USE_USB_CDC)

ISR(USART0_RX_vect) {
  rxByte(UDR0);
}

ISR(USART0_UDRE_vect) {
  UDR0 = txBuf[txPos++];
  if (txPos == txLen)
    UCSR0B &= ~(1 << UDRIE0);
}

#endif

#define mem_barrier() asm("" \
                          : \
                          : \
                          : "memory")

bool usartTransmitPacket(byte *buf, byte len)  // returns false if another transfer already in progress
{
  if (len == 0)
    return true;
#if defined(USE_USB_CDC)
  if (!Serial || Serial.availableForWrite() < len)  // host not connected or not reading - skip this frame
    return false;
  Serial.write(buf, len);
  return true;
#else
  bool ok = false;
  noInterrupts();
  if (txPos == txLen) {
    interrupts();
    memcpy(txBuf, buf, min(sizeof(txBuf), len));
    noInterrupts();
    mem_barrier();
    txPos = 0;
    txLen = len;
    UCSR0B |= (1 << UDRIE0);
    ok = true;
  }
  interrupts();
  return ok;
#endif
}

bool usartGetPacket(byte *buf, byte len) {
#if defined(USE_USB_CDC)
  while (Serial.available() > 0)
    rxByte((byte)Serial.read());
#endif
  bool ok = false;
  noInterrupts();
  if (!packetQueue.empty()) {
    byte slot = packetQueue[0];
    interrupts();
    memcpy(buf, &rxBuf[slot * 64], min(len, 64));
    noInterrupts();
    mem_barrier();
    rxSlots &= ~(1 << slot);
    packetQueue.remove(0);
    ok = true;
  }
  interrupts();
  return ok;
}
