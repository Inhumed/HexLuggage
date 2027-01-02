using System.Text.RegularExpressions;

namespace Packaging
{
    /// <summary>
    /// Takes secrets out of a text before it goes to a log. Errors of servers and programs can repeat an address with a
    /// token in it, or a whole command. Names of PCs and people may stay.
    /// </summary>
    public static class SecretText
    {
        private const string Hidden = "(hidden)";
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        // https://name:password@server
        private static readonly Regex SignIn = new Regex(@"(\b[a-z][a-z0-9+.-]*://)[^/\s@""']+@", Options);

        // Everything after the question mark or the # of a web address, because any part of it can be a token.
        private static readonly Regex Query = new Regex(@"(\bhttps?://[^\s?#""'<>]+[?#])[^\s""'<>]+", Options);

        // Authorization: Bearer abc
        private static readonly Regex Header = new Regex(@"\b(bearer|basic)\s+[a-z0-9+/=._~-]{8,}", Options);

        // password=abc, "client_secret": "abc", --token abc
        private static readonly Regex Named = new Regex(@"((?:password|passwd|pwd|secret|token|api[_-]?key|access[_-]?key"
            + @"|account[_-]?key|signature)""?(?:\s*[=:]\s*|(?<=--[a-z_-]*)\s+))(?:""[^""]*""|'[^']*'|[^\s;,&""']+)", Options);

        // What sign-in services give out: three long parts with dots between them.
        private static readonly Regex Signed = new Regex(@"\beyJ[a-z0-9_-]{8,}\.[a-z0-9_-]+(\.[a-z0-9_-]*)?", Options);

        public static string Hide(string text)
        {
            text = SignIn.Replace(text, "$1" + Hidden + "@");
            text = Query.Replace(text, "$1" + Hidden);
            text = Header.Replace(text, "$1 " + Hidden);
            text = Signed.Replace(text, Hidden);
            return Named.Replace(text, "$1" + Hidden);
        }
    }
}
