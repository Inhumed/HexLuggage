using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.Plugins
{
    /// <summary>One bar of a chart. It has its own number beside it, so nobody has to guess it.</summary>
    public sealed class PluginBar
    {
        private PluginBar() { }

        public string Title { get; private set; }
        /// <summary>Null when nobody knows it. That is not the same as 0, so it never shows as 0.</summary>
        public int? Value { get; private set; }
        /// <summary>The number in words, for the window and the command line.</summary>
        public string Text => Value?.ToString(CultureInfo.CurrentCulture) ?? "Not known";
        /// <summary>The tag of the rows that it counts. Empty when there are none to show.</summary>
        public string Tag { get; private set; }

        internal static PluginBar Read(JObject data, string place)
        {
            PluginJson json = PluginJson.Read(data, "A bar in " + place, "title", "value", "tag");
            return new PluginBar
            {
                Title = json.GetText("title", 100, isRequired: true), Value = json.GetKnownCount("value"),
                Tag = json.GetText("tag", 40)
            };
        }
    }

    /// <summary>A chart on a plugin's page. The plugin gives only names and numbers, and the window draws it.</summary>
    public sealed class PluginChart
    {
        /// <summary>One bar below the other, for things with names.</summary>
        public const string Bars = "bars";
        /// <summary>One bar beside the other, for days or months.</summary>
        public const string Days = "days";
        internal const int MostCharts = 3;
        private const int MostBars = 31;

        private PluginChart() { }

        public string Title { get; private set; }
        /// <summary>What it counts, in one sentence.</summary>
        public string Text { get; private set; }
        public string Kind { get; private set; }
        public IReadOnlyList<PluginBar> All { get; private set; }
        /// <summary>The longest bar. Never 0, so that it can be divided by.</summary>
        public int Highest => All.Select(bar => bar.Value ?? 0).Concat(new[] { 1 }).Max();

        internal static PluginChart Read(JObject data, string place)
        {
            string here = "A chart in " + place;
            PluginJson json = PluginJson.Read(data, here, "title", "text", "kind", "bars");
            var chart = new PluginChart
            {
                Title = json.GetText("title", 100, isRequired: true), Text = json.GetText("text", 300),
                Kind = json.GetChoice("kind", Bars, Days),
                All = json.GetObjects("bars", bar => PluginBar.Read(bar, place))
            };
            return chart.All.Count >= 1 && chart.All.Count <= MostBars ? chart
                : throw PluginJson.Refuse(here + " needs 1 to " + MostBars + " bars");
        }
    }
}
