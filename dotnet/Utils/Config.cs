using System.Globalization;
using System.Xml.Serialization;

namespace SimRailMQTTArduinoBridge.Utils
{
    /*
     * @brief Role of a configured Arduino pin.
     */
    public enum PinType
    {
        DigitalInput,
        DigitalOutput,
        AnalogInput,
        AnalogOutput,
        CustomInput,
        CustomOutput
    }

    /*
     * @brief Internal resistor mode of a digital input (AVR boards support pull-up only).
     */
    public enum PinPull
    {
        None,
        PullUp
    }

    /*
     * @brief Unit of results written to an AnalogOutput (PWM) pin.
     */
    public enum PwmUnit
    {
        Raw,
        Percent
    }

    /*
     * @brief How rules of a pin are ordered before matching.
     *        Auto: most specific rule wins regardless of its position in the file.
     *        Manual: first matching rule in file order wins.
     */
    public enum RuleOrder
    {
        Auto,
        Manual
    }

    /*
     * @brief A single mapping rule.
     *        or by range min (inclusive) .. max (exclusive). A rule without any condition always matches.
     *        The first matching rule wins and its 'result' is used.
     */
    [Serializable]
    public class MappingRule
    {
        private static readonly HashSet<string> Operators = new() { "<", "lt", "<=", "le", ">", "gt", ">=", "ge", "==", "eq", "!=", "ne" };

        [XmlAttribute] public string? op;
        [XmlAttribute] public string? value;
        [XmlAttribute] public string? min;
        [XmlAttribute] public string? max;
        [XmlAttribute] public string result = "0";
        /// <summary>Linear MAP: when both are set, min..max (both inclusive) is scaled to resultMin..resultMax.</summary>
        [XmlAttribute] public string? resultMin;
        [XmlAttribute] public string? resultMax;

        public bool IsMap => !string.IsNullOrEmpty(resultMin) && !string.IsNullOrEmpty(resultMax);

        /*
         * @brief Distance from a value to this rule's min..max range (0 when inside); used to clamp MAP rules.
         * @param x Value to test.
         * @return Distance to the range.
         */
        public double DistanceToRange(double x)
        {
            double lo = Parse(min!), hi = Parse(max!);
            return x < lo ? lo - x : x > hi ? x - hi : 0;
        }

        private static double Parse(string s) => double.Parse(s, CultureInfo.InvariantCulture);

        /*
         * @brief Checks whether a value satisfies this rule (operator or min/max range).
         * @param x Value to test.
         * @return True if the rule matches.
         */
        public bool Matches(double x)
        {
            if (!string.IsNullOrEmpty(op) && !string.IsNullOrEmpty(value))
            {
                double v = Parse(value);
                return op switch
                {
                    "<" or "lt" => x < v,
                    "<=" or "le" => x <= v,
                    ">" or "gt" => x > v,
                    ">=" or "ge" => x >= v,
                    "==" or "eq" => x == v,
                    "!=" or "ne" => x != v,
                    _ => throw new InvalidOperationException($"Unknown operator '{op}'")
                };
            }
            if (!string.IsNullOrEmpty(min) && x < Parse(min)) return false;
            if (!string.IsNullOrEmpty(max) && (IsMap ? x > Parse(max) : x >= Parse(max))) return false;
            return true;
        }

        /*
         * @brief Computes the rule result: a constant, or a linear interpolation when resultMin/resultMax are set.
         * @param x Input value that matched this rule.
         * @return Result value.
         */
        public double Compute(double x)
        {
            if (!IsMap) return Parse(result);
            double lo = Parse(min!), hi = Parse(max!);
            double t = Math.Clamp((x - lo) / (hi - lo), 0, 1);
            double rLo = Parse(resultMin!), rHi = Parse(resultMax!);
            return rLo + t * (rHi - rLo);
        }

        /*
         * @brief Computes the rule specificity used for automatic ordering (lower sorts first).
         *        Groups: 0 = equality, 1 = bounded range (narrowest first), 2 = lower bounds (highest bound first),
         *        3 = upper bounds (lowest bound first), 4 = everything else (!=, unconditional).
         * @return Group and key within the group.
         */
        public (int Group, double Key) Specificity()
        {
            bool hasOp = !string.IsNullOrEmpty(op) && !string.IsNullOrEmpty(value);
            if (hasOp)
            {
                double v = Parse(value!);
                return op switch
                {
                    "==" or "eq" => (0, 0),
                    ">" or "gt" or ">=" or "ge" => (2, -v),
                    "<" or "lt" or "<=" or "le" => (3, v),
                    _ => (4, 0)
                };
            }

            bool hasMin = !string.IsNullOrEmpty(min);
            bool hasMax = !string.IsNullOrEmpty(max);
            if (hasMin && hasMax) return (1, Parse(max!) - Parse(min!));
            if (hasMin) return (2, -Parse(min!));
            if (hasMax) return (3, Parse(max!));
            return (4, 1);
        }

        /*
         * @brief Validates the rule:
         * @param errors List receiving error descriptions.
         * @param context Text identifying the owning pin (used in messages).
         */
        public void Validate(List<string> errors, string context)
        {
            static bool IsNumber(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

            bool hasOp = !string.IsNullOrEmpty(op);
            bool hasValue = !string.IsNullOrEmpty(value);
            if (hasOp != hasValue)
                errors.Add($"{context}: 'op' and 'value' must be used together.");
            if (hasOp && !Operators.Contains(op!))
                errors.Add($"{context}: unknown operator '{op}'.");
            if (hasValue && !IsNumber(value))
                errors.Add($"{context}: invalid value '{value}'.");
            if (!string.IsNullOrEmpty(min) && !IsNumber(min))
                errors.Add($"{context}: invalid min '{min}'.");
            if (!string.IsNullOrEmpty(max) && !IsNumber(max))
                errors.Add($"{context}: invalid max '{max}'.");
            if (!IsNumber(result))
                errors.Add($"{context}: invalid result '{result}'.");
            if (string.IsNullOrEmpty(resultMin) != string.IsNullOrEmpty(resultMax))
                errors.Add($"{context}: 'resultMin' and 'resultMax' must be used together.");
            if (IsMap)
            {
                if (!IsNumber(resultMin) || !IsNumber(resultMax))
                    errors.Add($"{context}: invalid resultMin/resultMax.");
                if (!IsNumber(min) || !IsNumber(max))
                    errors.Add($"{context}: MAP requires numeric 'min' and 'max'.");
                else if (Parse(min!) >= Parse(max!))
                    errors.Add($"{context}: MAP requires min < max.");
            }
        }
    }

    /*
     * @brief Mapping between an Arduino pin and an MQTT topic, including the value translation rules.
     */
    [Serializable]
    public class PinMapping
    {
        [XmlAttribute] public int pinNumber;
        [XmlAttribute] public PinType type;
        [XmlAttribute] public string topic = "";
        /// <summary>Internal pull-up for DigitalInput pins (input is then active-low); None = floating.</summary>
        [XmlAttribute] public PinPull pull = PinPull.None;
        /// <summary>For AnalogOutput: Raw = results are PWM 0-255, Percent = results are 0-100 %.</summary>
        [XmlAttribute] public PwmUnit pwmUnit = PwmUnit.Raw;
        /// <summary>Value used when no rule matches; when empty, nothing is published / written.</summary>
        [XmlAttribute] public string? defaultResult;
        [XmlElement("Rule")] public List<MappingRule> rules = new();
        /// <summary>Auto (default): most specific rule wins regardless of file order; Manual: first match in file order.</summary>
        [XmlAttribute] public RuleOrder ruleOrder = RuleOrder.Auto;
        /// <summary>CustomInput / CustomOutput: channel id (0-254) implemented by a handler in the Arduino sketch (pinNumber is ignored).</summary>
        [XmlAttribute] public int customId = -1;
        /// <summary>Custom pins: comma-separated init bytes (0-254, decimal or 0x..) passed to the Arduino handler, e.g. an I2C address.</summary>
        [XmlAttribute] public string? args;
        /// <summary>CustomInput: how often (ms) the Arduino handler is polled.</summary>
        [XmlAttribute] public int pollMs = 100;

        private List<MappingRule>? _orderedRules;

        private List<MappingRule> OrderedRules => _orderedRules ??= ruleOrder == RuleOrder.Manual
            ? rules
            : rules.Select((r, i) => (r, i)).OrderBy(t => t.r.Specificity().Group).ThenBy(t => t.r.Specificity().Key).ThenBy(t => t.i).Select(t => t.r).ToList();

        public bool IsInput => type == PinType.DigitalInput || type == PinType.AnalogInput || type == PinType.CustomInput;

        public bool IsCustom => type == PinType.CustomInput || type == PinType.CustomOutput;

        public const int MaxCustomArgs = 16;
        public const int MaxCustomPollMs = 16383;

        /*
         * @brief Parses the 'args' attribute into bytes.
         * @param bytes Parsed bytes (empty when args is not set).
         * @return True if every item is a number 0-254 (decimal or 0x hex).
         */
        public bool TryGetArgBytes(out byte[] bytes)
        {
            bytes = [];
            if (string.IsNullOrWhiteSpace(args)) return true;

            var list = new List<byte>();
            foreach (string item in args.Split(',', StringSplitOptions.TrimEntries))
            {
                bool hex = item.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                bool ok = hex
                    ? int.TryParse(item[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n)
                    : int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                if (!ok || n < 0 || n > 254) return false;
                list.Add((byte)n);
            }
            bytes = list.ToArray();
            return true;
        }

        /*
         * @brief Maps a value using the first matching rule, or defaultResult if none match.
         * @param x Input value (pin reading or MQTT value).
         * @param result Mapped value.
         * @return True if a mapping was found.
         */
        public bool TryMap(double x, out double result)
        {
            foreach (var r in OrderedRules)
            {
                if (r.Matches(x)) { result = r.Compute(x); return true; }
            }

            // Outside every rule: MAP rules clamp to the nearest range edge (resultMin / resultMax).
            MappingRule? nearest = null;
            double nearestDistance = double.MaxValue;
            foreach (var r in OrderedRules.Where(r => r.IsMap))
            {
                double d = r.DistanceToRange(x);
                if (d < nearestDistance) { nearestDistance = d; nearest = r; }
            }
            if (nearest != null)
            {
                result = nearest.Compute(x);
                return true;
            }
            if (!string.IsNullOrEmpty(defaultResult))
            {
                result = double.Parse(defaultResult, CultureInfo.InvariantCulture);
                return true;
            }
            result = 0;
            return false;
        }

        /*
         * @brief Validates the pin: topic, pin number range, defaultResult and all rules.
         * @param errors List receiving error descriptions.
         */
        public void Validate(List<string> errors)
        {
            string context = IsCustom ? $"Custom {customId} ({type})" : $"Pin {pinNumber} ({type})";
            if (string.IsNullOrWhiteSpace(topic))
                errors.Add($"{context}: topic is empty.");
            if (IsCustom)
            {
                if (customId < 0 || customId > 254)
                    errors.Add($"{context}: customId is required and must be 0-254.");
                if (!TryGetArgBytes(out var argBytes))
                    errors.Add($"{context}: invalid args '{args}' (expected numbers 0-254, decimal or 0x hex, comma separated).");
                else if (argBytes.Length > MaxCustomArgs)
                    errors.Add($"{context}: too many args (max {MaxCustomArgs}).");
                if (type == PinType.CustomInput && (pollMs < 1 || pollMs > MaxCustomPollMs))
                    errors.Add($"{context}: pollMs must be 1-{MaxCustomPollMs}.");
            }
            else
            {
                if (pinNumber < 0 || pinNumber > 253)
                    errors.Add($"{context}: pin number out of range.");
                if (type != PinType.AnalogInput && pinNumber is 0 or 1)
                    errors.Add($"{context}: digital pins 0 and 1 are reserved for the serial (USART) link and cannot be used.");
            }
            if (!string.IsNullOrEmpty(defaultResult) && !double.TryParse(defaultResult, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                errors.Add($"{context}: invalid defaultResult '{defaultResult}'.");
            if (rules.Count == 0 && string.IsNullOrEmpty(defaultResult))
                errors.Add($"{context}: no rules and no defaultResult.");
            foreach (var rule in rules)
                rule.Validate(errors, context);
        }
    }

    /*
     * @brief MQTT broker connection settings.
     */
    [Serializable]
    public class MqttConfig
    {
        [XmlAttribute] public string host = "localhost";
        [XmlAttribute] public int port = 1883;
        [XmlAttribute] public string? username;
        [XmlAttribute] public string? password;
        [XmlAttribute] public string clientId = "simrail-arduino-bridge";
    }

    /*
     * @brief Root configuration: serial port, MQTT broker and pin mappings.
     */
    [Serializable]
    public class Config
    {
        [XmlAttribute] public string portName = "";
        [XmlAttribute] public int baudRate = 115200;
        public MqttConfig mqtt = new();
        [XmlArray("pins"), XmlArrayItem("Pin")]
        public List<PinMapping> pins = new();

        /*
         * @brief Validates the whole configuration, including duplicate pin assignments.
         * @return List of error descriptions (empty when the configuration is valid).
         */
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(mqtt.host))
                errors.Add("MQTT host is empty.");

            foreach (var pin in pins)
                pin.Validate(errors);

            // Kinds: 0 = digital pins, 1 = analog inputs (A-index space), 2 = custom inputs, 3 = custom outputs (own id space).
            foreach (var group in pins.GroupBy(p => (Kind: p.type == PinType.CustomInput ? 2 : p.type == PinType.CustomOutput ? 3 : p.type == PinType.AnalogInput ? 1 : 0,
                                                     Number: p.IsCustom ? p.customId : p.pinNumber)).Where(g => g.Count() > 1))
                errors.Add($"{(group.Key.Kind >= 2 ? "Custom channel" : "Pin")} {group.Key.Number} is configured more than once.");

            return errors;
        }
    }
}
