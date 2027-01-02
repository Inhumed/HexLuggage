using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Packaging.Plugins
{
    /// <summary>One question of a plugin: on a page of an action, or in its settings.</summary>
    public sealed class PluginField
    {
        // There is no kind for a password, because the tool never keeps one.
        public const string Text = "text";
        public const string LongText = "long";
        public const string YesNo = "yesno";
        public const string Choice = "choice";
        public const string Number = "number";
        public const string Folder = "folder";
        public const string File = "file";

        internal const int LongestValue = 4000;
        private const string KeyRule = "^[a-z][A-Za-z0-9]{0,39}$";

        private PluginField() { }

        public string Key { get; private set; }
        public string Title { get; private set; }
        public string Hint { get; private set; }
        public string Kind { get; private set; }
        public bool IsRequired { get; private set; }
        /// <summary>What can be chosen, for the kind choice.</summary>
        public IReadOnlyList<string> Choices { get; private set; }
        /// <summary>What it holds until somebody changes it. Yes and no are the words yes and no.</summary>
        public string Value { get; private set; }
        /// <summary>True for a setting that all packagers share. Only settings have this.</summary>
        public bool IsForEveryone { get; private set; }

        internal static bool IsKey(string text) => Regex.IsMatch(text ?? "", KeyRule);

        internal static IReadOnlyList<PluginField> ReadAll(PluginJson json, string name, string place, bool isSetting)
        {
            const int most = 40;
            IReadOnlyList<PluginField> fields = json.GetObjects(name, data => Read(data, place, isSetting));
            if (fields.Count > most) { throw PluginJson.Refuse(place + " has more than " + most + " fields"); }
            // Without regard for case, because the wizard names its controls after them.
            string twice = fields.GroupBy(field => field.Key, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1)?.Key;
            if (twice != null) { throw PluginJson.Refuse(place + " has the field " + twice + " twice"); }
            return fields;
        }

        private static PluginField Read(JObject data, string place, bool isSetting)
        {
            var known = new List<string> { "key", "title", "hint", "kind", "choices", "value", "required" };
            if (isSetting) { known.Add("scope"); }
            PluginJson json = PluginJson.Read(data, "A field of " + place, known.ToArray());
            var field = new PluginField
            {
                Key = json.GetText("key", 40, isRequired: true),
                Title = json.GetText("title", 100, isRequired: true),
                Hint = json.GetText("hint", 500),
                Kind = json.GetChoice("kind", Text, LongText, YesNo, Choice, Number, Folder, File),
                IsRequired = json.GetFlag("required"),
                Choices = json.GetTexts("choices", 100),
                Value = json.GetText("value", LongestValue),
                IsForEveryone = isSetting && json.GetChoice("scope", "person", "everyone") == "everyone"
            };
            if (!IsKey(field.Key))
            {
                throw PluginJson.Refuse(place + ": the key " + field.Key + " must start with a small letter and may "
                    + "only have letters and digits");
            }
            if (field.Kind == Choice != field.Choices.Count > 0)
            {
                throw PluginJson.Refuse(place + ": " + field.Key + " needs choices when its kind is choice, and only "
                    + "then");
            }
            if (field.Value.Length == 0)
            {
                field.Value = field.Kind == YesNo ? "no" : field.Kind == Choice ? field.Choices[0] : "";
            }
            string problem = field.Value.Length == 0 ? "" : field.GetProblem(field.Value);
            if (problem.Length == 0) { return field; }
            throw PluginJson.Refuse(place + ": the value of " + field.Key + " is wrong. " + problem.TrimEnd('.'));
        }

        /// <summary>Says what is wrong with an answer, or gives an empty text.</summary>
        public string GetProblem(string value)
        {
            if (value.Length == 0) { return IsRequired ? "Enter something here." : ""; }
            if (value.Length > LongestValue) { return "Enter less than " + LongestValue + " characters."; }
            switch (Kind)
            {
                case YesNo: return value == "yes" || value == "no" ? "" : "Enter yes or no.";
                case Choice: return Choices.Contains(value) ? "" : "Enter one of: " + string.Join(", ", Choices);
                case Number:
                    return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
                        ? "" : "Enter a whole number.";
                default: return "";
            }
        }
    }
}
