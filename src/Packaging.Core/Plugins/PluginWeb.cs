using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace Packaging.Plugins
{
    /// <summary>For a plugin that is a C# program: asks a server, and tells "not done" from "nobody knows".</summary>
    public static class PluginWeb
    {
        private const int MostTries = 3;
        private static readonly TimeSpan UsualWait = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

        /// <param name="method">GET or POST.</param>
        /// <param name="address">The whole address.</param>
        /// <param name="authorization">The sign-in, which only goes to this address. Empty for none.</param>
        /// <param name="json">What to send. Null for none.</param>
        /// <exception cref="NotDoneException">The server was not reached.</exception>
        /// <exception cref="IOException">The server was reached and gave no answer.</exception>
        public static WebAnswer Ask(string method, string address, string authorization, string json)
        {
            var request = (HttpWebRequest)WebRequest.Create(address);
            request.Method = method;
            request.Accept = "application/json";
            request.UserAgent = "PackagingTool";
            if (authorization.Length > 0) { request.Headers[HttpRequestHeader.Authorization] = authorization; }
            request.Timeout = request.ReadWriteTimeout = 60000;
            // Otherwise the sign-in could end up at another address.
            request.AllowAutoRedirect = false;
            // Many companies only let people out who sign in with their Windows account.
            if (request.Proxy != null) { request.Proxy.Credentials = CredentialCache.DefaultNetworkCredentials; }
            try
            {
                if (json != null) { Write(request, json); }
                using (var response = (HttpWebResponse)request.GetResponse()) { return Read(response); }
            }
            catch (WebException error) when (error.Response is HttpWebResponse refused)
            {
                using (refused) { return Read(refused); }
            }
            catch (WebException error)
            {
                string problem = request.RequestUri.Host + " didn't answer. " + error.Message;
                WebExceptionStatus[] early =
                {
                    WebExceptionStatus.NameResolutionFailure, WebExceptionStatus.ProxyNameResolutionFailure,
                    WebExceptionStatus.ConnectFailure, WebExceptionStatus.TrustFailure,
                    WebExceptionStatus.SecureChannelFailure
                };
                throw early.Contains(error.Status) ? new NotDoneException(problem, error)
                    : new IOException(problem, error);
            }
        }

        /// <summary>Asks up to three times while the server says that it is busy, and doesn't wait long.</summary>
        /// <param name="ask">Asks once.</param>
        /// <param name="who">The server, for the person who waits.</param>
        /// <param name="wait">Waits. Tests have their own.</param>
        /// <param name="progress">Gets a line to show.</param>
        public static WebAnswer AskPatiently(Func<WebAnswer> ask, string who, Action<TimeSpan> wait,
            Action<string> progress)
        {
            for (int attempt = 1; ; attempt++)
            {
                WebAnswer answer = ask();
                TimeSpan time = answer.Wait ?? UsualWait;
                if (!answer.IsBusy || attempt == MostTries || time > LongestWait) { return answer; }
                progress(who + " is busy. Trying again in " + Math.Ceiling(time.TotalSeconds) + " seconds");
                wait(time);
            }
        }

        private static void Write(HttpWebRequest request, string json)
        {
            request.ContentType = "application/json";
            byte[] bytes = new UTF8Encoding(false).GetBytes(json);
            using (Stream body = request.GetRequestStream()) { body.Write(bytes, 0, bytes.Length); }
        }

        private static WebAnswer Read(HttpWebResponse response)
        {
            using (Stream stream = response.GetResponseStream() ?? Stream.Null)
            using (var reader = new StreamReader(stream))
            {
                bool hasWait = int.TryParse(response.Headers[HttpResponseHeader.RetryAfter], out int seconds);
                return new WebAnswer((int)response.StatusCode, reader.ReadToEnd(),
                    hasWait ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null);
            }
        }
    }

    /// <summary>What a server answered.</summary>
    public sealed class WebAnswer
    {
        public WebAnswer(int code, string text, TimeSpan? wait)
        {
            Code = code;
            Text = text;
            Wait = wait;
        }

        public int Code { get; }
        public string Text { get; }
        /// <summary>How long it asks to wait. Null when it doesn't say.</summary>
        public TimeSpan? Wait { get; }
        public bool IsGood => Code >= 200 && Code < 300;
        /// <summary>It took nothing, and asking again can help.</summary>
        public bool IsBusy => Code == 429 || Code == (int)HttpStatusCode.ServiceUnavailable;
        /// <summary>False for a fault inside the server, which may have done the work before it.</summary>
        public bool IsSurelyNotDone => !IsGood && (Code < 500 || IsBusy);
    }

    /// <summary>It is sure that the server did nothing.</summary>
    public sealed class NotDoneException : IOException
    {
        public NotDoneException(string message, Exception cause = null) : base(message, cause) { }
    }
}
