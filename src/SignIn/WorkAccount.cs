using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Packaging.Plugins;

namespace Packaging.SignIn
{
    /// <summary>
    /// The work account of the person, for Microsoft Graph. Windows does the sign-in and keeps it. The token is only in
    /// memory, and ends up in no file, no log and no message.
    /// </summary>
    internal static class WorkAccount
    {
        private const string Ask = "Ask me";
        private const string Stop = "Stop";
        private const int ClosingMilliseconds = 1000;

        /// <summary>Lets the person say what happens when Windows needs them.</summary>
        public static JObject MakeField()
        {
            return new JObject
            {
                ["key"] = "signIn", ["title"] = "If Windows needs you for the sign-in", ["kind"] = "choice",
                ["choices"] = new JArray(Ask, Stop), ["value"] = Ask,
                ["hint"] = "Windows then shows its own window. This tool never sees your password."
            };
        }

        /// <summary>Whether Windows may open its window.</summary>
        public static bool CanAsk(IReadOnlyDictionary<string, string> answers)
        {
            return !answers.TryGetValue("signIn", out string choice) || choice != Stop;
        }

        /// <summary>What is wrong with the two IDs from Microsoft Entra. Empty when nothing is.</summary>
        public static string GetProblem(string clientId, string tenant)
        {
            if (!Guid.TryParseExact(clientId, "D", out _))
            {
                return "The application ID is missing or wrong. It looks like 00000000-0000-0000-0000-000000000000.";
            }
            // It becomes a part of the sign-in address, so nothing else may be in it.
            return Regex.IsMatch(tenant, @"^[A-Za-z0-9][A-Za-z0-9.-]{1,100}\z") ? ""
                : "The tenant is missing or wrong. Enter its ID, or a name such as example.com.";
        }

        /// <summary>Signs in, and returns the token.</summary>
        /// <param name="clientId">The plugin's registration in Microsoft Entra.</param>
        /// <param name="tenant">The organization at Microsoft.</param>
        /// <param name="permission">The one permission at Microsoft Graph, such as Mail.Send.</param>
        /// <param name="canAsk">Whether Windows may show its sign-in window.</param>
        /// <param name="log">Gets the reasons. Never the token.</param>
        /// <param name="account">Gets the name of the account.</param>
        /// <exception cref="NotDoneException">Nobody is signed in now.</exception>
        public static string SignIn(string clientId, string tenant, string permission, bool canAsk, Action<string> log,
            out string account)
        {
            using (var stop = new PluginStop())
            {
                try
                {
                    string token = SignIn(clientId, tenant, permission, canAsk, log, stop.Token, out account);
                    // Stop came while Windows was done already. Nothing may be sent any more.
                    if (stop.IsAsked) { throw new OperationCanceledException(); }
                    return token;
                }
                catch (Exception error) when (stop.IsAsked && (error is OperationCanceledException
                    || error is NotDoneException))
                {
                    log("Warning: Stop was pressed during the sign-in");
                    // The window belongs to Windows, which closes it in its own time. If this program ended first,
                    // nobody would close it.
                    Thread.Sleep(ClosingMilliseconds);
                    throw new NotDoneException("The sign-in was stopped.", error);
                }
            }
        }

        private static string SignIn(string clientId, string tenant, string permission, bool canAsk, Action<string> log,
            CancellationToken stop, out string account)
        {
            string[] permissions = { "https://graph.microsoft.com/" + permission };
            try
            {
                IPublicClientApplication application = PublicClientApplicationBuilder.Create(clientId)
                    .WithAuthority(AzureCloudInstance.AzurePublic, tenant).WithDefaultRedirectUri()
                    .WithParentActivityOrWindow(GetWindow).WithBroker(new BrokerOptions(
                        BrokerOptions.OperatingSystems.Windows) { Title = "Packaging tool" }).Build();
                AuthenticationResult result;
                try
                {
                    result = application.AcquireTokenSilent(permissions, PublicClientApplication.OperatingSystemAccount)
                        .ExecuteAsync(stop).GetAwaiter().GetResult();
                }
                catch (MsalUiRequiredException error)
                {
                    log("Windows needs the person for the sign-in: " + error.ErrorCode);
                    if (!canAsk)
                    {
                        throw new NotDoneException("Windows needs you for the sign-in, and this run may not ask.",
                            error);
                    }
                    result = application.AcquireTokenInteractive(permissions).ExecuteAsync(stop).GetAwaiter()
                        .GetResult();
                }
                account = result.Account?.Username ?? "";
                return result.AccessToken;
            }
            catch (MsalException error)
            {
                log("Error: The sign-in ended with " + error.ErrorCode + ". " + error.Message);
                bool isStopped = error.ErrorCode == MsalError.AuthenticationCanceledError;
                throw new NotDoneException(isStopped ? "The sign-in was closed." : (error is MsalServiceException
                    ? "Microsoft refused the sign-in: " : "Windows could not sign in: ") + GetFirstLine(error.Message),
                    error);
            }
        }

        /// <summary>What Microsoft Graph says about an answer that is no good: the code, and its own words.</summary>
        public static string Describe(WebAnswer answer)
        {
            return "Microsoft Graph answered with code " + answer.Code + GetReason(answer.Text) + ".";
        }

        private static string GetReason(string text)
        {
            try
            {
                JToken error = JObject.Parse(text)["error"];
                return error is JObject ? ", " + error["code"] + ": " + GetFirstLine((string)error["message"]) : "";
            }
            // A company's web filter can answer with a page of its own.
            catch (JsonException) { return ", and not in the way that Graph does. A web filter may be in between"; }
        }

        private static string GetFirstLine(string text)
        {
            const int longest = 300;
            string line = (text ?? "").Split('\r', '\n')[0].TrimEnd('.');
            return line.Length <= longest ? line : line.Substring(0, longest) + "...";
        }

        /// <summary>The window that the person uses now, usually the wizard. The sign-in opens in front.</summary>
        private static IntPtr GetWindow()
        {
            IntPtr active = GetForegroundWindow();
            return active != IntPtr.Zero ? active : GetDesktopWindow();
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();
    }
}
