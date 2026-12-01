namespace SimRailMQTTArduinoBridge.Utils
{
    /*
     * @brief Serial protocol helpers: packet builders (PC -> Arduino) and frame decoding helpers (Arduino -> PC).
     */
    public static class Protocol
    {
        public const byte EOT = 0xFF;

        /*
         * @brief Unpacks booleans packed 7 per byte (LSB first, so 0xFF never appears in data).
         * @param sourceBuffer Buffer containing packed bits.
         * @param bufferOffset Index of the first packed byte.
         * @param boolCount Number of booleans to read.
         * @return Array of unpacked booleans.
         */
        public static bool[] UnpackBytesToBools(IReadOnlyList<byte> sourceBuffer, int bufferOffset, int boolCount)
        {
            bool[] destBools = new bool[boolCount];

            for (int i = 0; i < boolCount; i++)
            {
                byte currentByte = sourceBuffer[bufferOffset + (i / 7)];
                destBools[i] = (currentByte & (1 << (i % 7))) != 0;
            }

            return destBools;
        }

        /*
         * @brief Builds an MQTT payload in the SimRail format: prefix 0x01 followed by a 4-byte float.
         * @param value Value to send.
         * @return 5-byte payload.
         */
        public static byte[] BuildMqttFloatPayload(float value)
        {
            byte[] payload = new byte[4];
            BitConverter.GetBytes(value).CopyTo(payload, 0);
            return payload;
        }

        /*
         * @brief Computes the expected
         *        Frame layout: [analogCount][analog * 2 bytes][digitalCount][digitalByteCount][digital bytes].
         * @param analogCount Number of analog readings.
         * @param digitalCount Number of digital readings.
         * @return Expected frame length in bytes.
         */
        public static int ExpectedFrameLength(int analogCount, int digitalCount) =>
            3 + analogCount * 2 + (digitalCount + 6) / 7;

        /*
         * @brief Builds a packet: EOT, 1, 2, 3, command, payload length, payload.
         * @param command Command identifier.
         * @param payload Payload bytes (must not contain 0xFF).
         * @return Packet ready to be written to the serial port.
         */
        static byte[] BuildPacket(Enums.CommandId command, params byte[] payload)
        {
            byte[] packet = new byte[6 + payload.Length];
            packet[0] = EOT;
            packet[1] = 1;
            packet[2] = 2;
            packet[3] = 3;
            packet[4] = (byte)command;
            packet[5] = (byte)payload.Length;
            payload.CopyTo(packet, 6);
            return packet;
        }

        /*
         * @brief Builds the START command packet (protocol version 1).
         * @return Packet bytes.
         */
        public static byte[] Start() => BuildPacket(Enums.CommandId.Start, 1);

        /*
         * @brief Builds a command configuring a digital pin.
         * @param pinNumber Arduino pin number.
         * @param isInput True for input, false for output.
         * @param pullUp True to enable the internal pull-up (inputs only).
         * @return Packet bytes.
         */
        public static byte[] EnableDigitalPin(int pinNumber, bool isInput, bool pullUp = false) =>
            isInput
                ? BuildPacket(Enums.CommandId.EnableDigitalInput, (byte)pinNumber, (byte)(pullUp ? 1 : 0))
                : BuildPacket(Enums.CommandId.EnableDigitalOutput, (byte)pinNumber);

        /*
         * @brief Builds a command configuring a PWM (analog output) pin.
         * @param pinNumber Arduino pin number.
         * @return Packet bytes.
         */
        public static byte[] EnableAnalogOutput(int pinNumber) =>
            BuildPacket(Enums.CommandId.EnableAnalogOutput, (byte)pinNumber);

        /*
         * @brief Builds a command setting a digital output state.
         * @param pinNumber Arduino pin number.
         * @param value True for HIGH, false for LOW.
         * @return Packet bytes.
         */
        public static byte[] SetDigitalOutput(int pinNumber, bool value) =>
            BuildPacket(Enums.CommandId.SetDigitalOutput, (byte)pinNumber, (byte)(value ? 1 : 0));

        /*
         * @brief Builds a command setting a PWM value, sent as two 7-bit bytes to avoid 0xFF.
         * @param pinNumber Arduino pin number.
         * @param value PWM value, clamped to 0-255.
         * @return Packet bytes.
         */
        public static byte[] SetAnalogOutput(int pinNumber, int value)
        {
            value = Math.Clamp(value, 0, 255);
            return BuildPacket(Enums.CommandId.SetAnalogOutput, (byte)pinNumber, (byte)((value >> 7) & 0x7F), (byte)(value & 0x7F));
        }
    }
}
