using System.Text.RegularExpressions;

namespace Packaging.JiraTickets
{
    /// <summary>
    /// The form in the customer portal that a ticket is made with. Its address holds all that Jira needs to know.
    /// </summary>
    internal sealed class JiraForm
    {
        // https://<site>.atlassian.net/servicedesk/customer/portal/<service project>/group/<any>/create/<request type>
        private const string Shape = @"^https://(?<host>[a-z0-9][a-z0-9-]*\.atlassian\.net)"
            + @"/servicedesk/customer/portal/(?<desk>\d{1,9})/(?:group/\d+/)?create/(?<type>\d{1,9})/?(?:\?.*)?\z";

        private JiraForm() { }

        /// <summary>Such as example.atlassian.net. A token only goes there and to api.atlassian.com.</summary>
        public string Host { get; private set; }
        public string DeskId { get; private set; }
        public string TypeId { get; private set; }

        /// <summary>Null when it is no address of a form in Jira Cloud.</summary>
        public static JiraForm Parse(string address)
        {
            Match match = Regex.Match((address ?? "").Trim(), Shape, RegexOptions.IgnoreCase);
            return !match.Success ? null : new JiraForm
            {
                Host = match.Groups["host"].Value.ToLowerInvariant(), DeskId = match.Groups["desk"].Value,
                TypeId = match.Groups["type"].Value
            };
        }
    }
}
