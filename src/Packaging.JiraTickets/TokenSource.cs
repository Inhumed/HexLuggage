using System;
using System.Threading;
using Packaging.Plugins;

namespace Packaging.JiraTickets
{
    /// <summary>Where the token comes from. A stored one for a service account could come later.</summary>
    internal interface ITokenSource
    {
        /// <summary>The token, or null when the person doesn't want to give one.</summary>
        /// <param name="email">The account.</param>
        /// <param name="host">The Jira site.</param>
        string Get(string email, string host);
    }

    /// <summary>Asks the person each time. Nothing keeps the token.</summary>
    internal sealed class AskingTokenSource : ITokenSource
    {
        private readonly string theme;

        /// <param name="theme">The colors of the wizard: System, Light or Dark.</param>
        public AskingTokenSource(string theme) => this.theme = theme;

        public string Get(string email, string host)
        {
            if (!Environment.UserInteractive)
            {
                throw new NotDoneException("Nobody is signed in who could enter the token.");
            }
            string token = null;
            Exception failure = null;
            // Windows only shows windows from such a thread.
            var thread = new Thread(() =>
            {
                try { token = new TokenWindow(email, host, theme).Ask(); }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return failure == null ? token
                : throw new NotDoneException("The window for the token didn't open. " + failure.Message, failure);
        }
    }
}
