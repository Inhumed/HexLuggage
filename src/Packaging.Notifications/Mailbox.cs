using System;
using System.IO;
using System.Net;
using System.Threading;
using Newtonsoft.Json;
using Packaging.Plugins;
using Packaging.SignIn;

namespace Packaging.Notifications
{
    /// <summary>
    /// Sends with the work account of the person, through Microsoft Graph. Windows does the sign-in and keeps it. The
    /// token is only in memory, and ends up in no file, no log and no message.
    /// </summary>
    internal class Mailbox
    {
        private readonly Action<string> log;

        public Mailbox(Action<string> log) => this.log = log;

        /// <summary>Signs in. Call it before anything says that a message is on its way.</summary>
        /// <param name="settings">Whose application it is.</param>
        /// <param name="canAsk">Whether Windows may show its sign-in window.</param>
        /// <param name="account">Gets the name of the account.</param>
        /// <exception cref="NotDoneException">Nobody is signed in now.</exception>
        public virtual string SignIn(NewsSettings settings, bool canAsk, out string account)
        {
            return WorkAccount.SignIn(settings.ClientId, settings.Tenant, "Mail.Send", canAsk, log, out account);
        }

        /// <exception cref="NotDoneException">The message was not sent.</exception>
        /// <exception cref="IOException">Nobody knows whether it was sent.</exception>
        public void Send(string token, NewsMessage message, Action<string> progress)
        {
            string text = message.ToJson().ToString(Formatting.None);
            WebAnswer answer = PluginWeb.AskPatiently(() => Post(token, text), "Microsoft", Wait, progress);
            if (answer.Code == (int)HttpStatusCode.Accepted) { return; }
            string problem = WorkAccount.Describe(answer);
            log("Warning: " + problem);
            throw answer.IsSurelyNotDone ? new NotDoneException(problem) : new IOException(problem);
        }

        protected virtual string Address => "https://graph.microsoft.com/v1.0/me/sendMail";

        protected virtual void Wait(TimeSpan time) => Thread.Sleep(time);

        /// <exception cref="NotDoneException">The server was not reached.</exception>
        /// <exception cref="IOException">The server was reached and gave no answer.</exception>
        protected virtual WebAnswer Post(string token, string text)
        {
            return PluginWeb.Ask("POST", Address, "Bearer " + token, text);
        }
    }
}
