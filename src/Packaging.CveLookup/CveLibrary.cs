using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Packaging.CveLookup
{
    /// <summary>The entries for some words: from today's kept answer, or else from the list.</summary>
    internal sealed class CveLibrary
    {
        private readonly CveSource source;
        private readonly CveCache cache;

        public CveLibrary(CveSource source, CveCache cache)
        {
            this.source = source;
            this.cache = cache;
        }

        /// <exception cref="System.IO.IOException">There is no kept answer, and the list can't be reached.</exception>
        public IReadOnlyList<CveEntry> Get(string words, Action<string> progress)
        {
            IReadOnlyList<JObject> entries = cache.Find(words, DateTime.UtcNow);
            if (entries == null)
            {
                entries = source.Search(words, progress);
                cache.Keep(words, entries, DateTime.UtcNow);
            }
            return entries.Select(CveEntry.Read).ToList();
        }

        public HashSet<string> ListAttacked() => source.ListAttacked();
    }
}
