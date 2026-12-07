namespace SimRailMQTTArduinoBridge.Utils
{
    /*
     * @brief Container for protocol-related enumerations.
     */
    public static class Enums
    {
        /*
         * @brief Command identifiers understood by the Arduino firmware (must match COMMAND_ID in serial.ino).
         */
        public enum CommandId : byte
        {
            Noop = 100,
            Start,
            EnableDigitalInput,
            EnableDigitalOutput,
            EnableAnalogOutput,
            SetDigitalOutput,
            SetAnalogOutput,
            EnableCustom,
            SetCustom
        };
    }
}
