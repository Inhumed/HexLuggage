namespace Packaging.Wizard
{
    /// <summary>The icons that every window of ours uses.</summary>
    internal static class WizardTheme
    {
        private const string Circle = "M 12,1 A 11,11 0 1 1 11.99,1 Z";
        private const string Triangle = "M 12,1.5 L 23.5,22 L 0.5,22 Z";
        private const string Octagon =
            "M 7.5,1 L 16.5,1 L 23,7.5 L 23,16.5 L 16.5,23 L 7.5,23 L 1,16.5 L 1,7.5 Z";

        /// <summary>Icons are drawn on a 24 x 24 grid, because WPF shows emoji in black and white.</summary>
        public static string GetIconShape(ResultState state)
        {
            if (state == ResultState.Warning) { return Triangle; }
            return state == ResultState.Error ? Octagon : Circle;
        }

        public static string GetIconMark(ResultState state)
        {
            switch (state)
            {
                case ResultState.Success: return "M 6.5,12.5 L 10.5,16.5 L 17.5,8";
                case ResultState.Warning: return "M 12,8.5 L 12,14.5 M 12,17 L 12,19.5";
                case ResultState.Error: return "M 7.5,7.5 L 16.5,16.5 M 16.5,7.5 L 7.5,16.5";
                default: return "M 12,5.5 L 12,8 M 12,10.5 L 12,18.5";
            }
        }
    }
}
