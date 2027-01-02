using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Packaging.JiraTickets
{
    /// <summary>The form that everybody uses, and the account of this person.</summary>
    internal sealed class TicketSettings
    {
        public TicketSettings(JObject values)
        {
            Form = JiraForm.Parse((string)values["form"]);
            Email = ((string)values["email"] ?? "").Trim();
        }

        /// <summary>Null when its address is missing or wrong.</summary>
        public JiraForm Form { get; }
        public string Email { get; }

        /// <summary>What has to be entered first. Empty when nothing is missing.</summary>
        public string GetProblem()
        {
            // Something, an @, and a name with a dot in it. A colon would end the name in a sign-in.
            return Form == null ? "The address of the form is missing or wrong. It looks like "
                    + "https://example.atlassian.net/servicedesk/customer/portal/1/group/2/create/3."
                : !Regex.IsMatch(Email, @"^[^\s@:<>""]+@[^\s@:<>""]+\.[^\s@:<>""]+\z")
                    ? "Your email address at Atlassian is missing or wrong." : "";
        }
    }
}
