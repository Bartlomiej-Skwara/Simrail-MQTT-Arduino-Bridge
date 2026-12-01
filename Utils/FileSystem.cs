using System.Xml.Serialization;

namespace SimRailMQTTArduinoBridge.Utils
{
    /*
     * @brief XML file serialization helpers.
     */
    public static class FileSystem
    {
        /*
         * @brief Serializes an object to an XML file.
         * @param filePath Destination file path.
         * @param objectToWrite Object to serialize.
         */
        public static void WriteToXmlFile<T>(string filePath, T objectToWrite) where T : new()
        {
            using var writer = new StreamWriter(filePath);
            new XmlSerializer(typeof(T)).Serialize(writer, objectToWrite);
        }

        /*
         * @brief Deserializes an object from an XML file.
         * @param filePath Source file path.
         * @return Deserialized object.
         */
        public static T ReadFromXmlFile<T>(string filePath) where T : new()
        {
            using var reader = new StreamReader(filePath);
            return (T)new XmlSerializer(typeof(T)).Deserialize(reader)!;
        }
    }
}
