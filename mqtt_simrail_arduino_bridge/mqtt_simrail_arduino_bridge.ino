#include <avr/sleep.h>
#include <avr/wdt.h>
#include <Bounce2.h>
#include "custom.h"

unsigned long CURRENT_TIME = 0;
unsigned long OLD_TIME = 0;

int analogInputs[NUM_ANALOG_INPUTS];
Bounce* digitalInputs[NUM_DIGITAL_PINS];
int digitalInputsCounter = 0;
bool digitalInputStates[NUM_DIGITAL_PINS];

void setup() {
#if !defined(USBCON)  // a watchdog reset would drop the USB connection on Leonardo / Micro
  wdt_enable(WDTO_4S);
#endif
  initUsart();
  set_sleep_mode(SLEEP_MODE_IDLE);
}

void generalUpdate() {
  OLD_TIME = CURRENT_TIME;
  CURRENT_TIME = millis();
  readAllAnalogsInputs();
  readAllDigitalInputs();
}

void readAllAnalogsInputs() {
  for (int i = 0; i < NUM_ANALOG_INPUTS; i++) {
    analogInputs[i] = analogRead(A0 + i);
  }
}

void readAllDigitalInputs(){
  int j = 0;
  for(int i = 0; i < NUM_DIGITAL_PINS; i++){
    if(digitalInputs[i] == NULL){
      continue;
    }
    digitalInputs[i]->update();
    digitalInputStates[j] = digitalInputs[i]->read();
    j++;
    digitalInputsCounter = j;
  }
}

void loop() {
  sleep_enable();
  customUpdate();
  if (serialRead() || millis() - OLD_TIME > 100) {
    wdt_reset();
    generalUpdate();
    serialWrite();
  } else {
    sleep_cpu();
  }
}
