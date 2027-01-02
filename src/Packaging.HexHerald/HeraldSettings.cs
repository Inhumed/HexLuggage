using System;
using Newtonsoft.Json.Linq;
using Packaging.SignIn;

namespace Packaging.HexHerald
{
    /// <summary>The two IDs from Microsoft Entra. They are no secrets.</summary>
    internal sealed class HeraldSettings
    {
        public HeraldSettings(JObject values)
        {
            ClientId = ((string)values["clientId"] ?? "").Trim();
            Tenant = ((string)values["tenant"] ?? "").Trim().ToLowerInvariant();
        }

        public string ClientId { get; }
        /// <summary>The organization whose Intune is meant. Each link to an app belongs to one.</summary>
        public string Tenant { get; }

        /// <summary>What has to be entered first. Empty when nothing is missing.</summary>
        public string GetProblem()
        {
            // A name such as example.com would work for the sign-in, but an organization can have several.
            return !Guid.TryParseExact(Tenant, "D", out _)
                ? "The tenant ID is missing or wrong. It looks like 00000000-0000-0000-0000-000000000000."
                : WorkAccount.GetProblem(ClientId, Tenant);
        }
    }
}
