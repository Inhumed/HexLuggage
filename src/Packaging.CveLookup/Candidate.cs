using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Packaging.Plugins;

namespace Packaging.CveLookup
{
    /// <summary>A product on the lists that may be ours. Only a person can say so: names can be alike.</summary>
    internal sealed class Candidate
    {
        public const int Most = 30;

        private static readonly Regex ForThisPc = new Regex(@"[\s_]for[\s_](desktop|windows)$", RegexOptions.IgnoreCase);

        private Candidate() { }

        /// <summary>Such as "Sample App by Sample Maker".</summary>
        public string Title { get; private set; }
        public int Count { get; private set; }
        /// <summary>The keys of the claims, because the sources can write the same name in other ways.</summary>
        public IReadOnlyList<string> Keys { get; private set; }
        /// <summary>The name is the same, and the maker fits as far as anybody can say.</summary>
        public bool IsLikely { get; private set; }

        /// <summary>
        /// The products with something of the words in their name. The likely ones come first, and then those with the
        /// same name of another maker.
        /// </summary>
        /// <param name="package">Our name for the package. It usually begins with the maker.</param>
        public static IReadOnlyList<Candidate> List(IEnumerable<CveEntry> entries, string words, string app,
            string package)
        {
            string[] parts = words.Split(' ').Select(ProductName.Simplify).Where(part => part.Length > 1).ToArray();
            string[] ours = { ProductName.Simplify(words), ProductName.Simplify(app) };
            string ourMaker = ProductName.Simplify(package.Split('.')[0]);
            var products = entries.Where(entry => !entry.IsRejected)
                .SelectMany(entry => entry.Claims.Select(claim => new { entry.Id, Claim = claim }))
                .GroupBy(item => ProductName.Simplify(item.Claim.Vendor) + "/"
                    + ProductName.Simplify(item.Claim.Product))
                .Select(group => new
                {
                    Hits = parts.Count(part => group.Key.Contains(part)),
                    IsSame = group.Any(item => IsSame(item.Claim, ours)),
                    IsOnNvd = group.Any(item => item.Claim.Source == CveClaim.Nvd),
                    IsOurMaker = IsOurMaker(group.Key.Split('/')[0], ours, ourMaker),
                    Candidate = new Candidate
                    {
                        Title = GetTitle(group.Select(item => item.Claim)),
                        Count = group.Select(item => item.Id).Distinct().Count(),
                        Keys = group.Select(item => item.Claim.Key).Distinct().OrderBy(key => key).ToList()
                    }
                })
                .Where(item => item.Hits > 0).ToList();
            // NVD often knows an app by the name of a person, or by an earlier maker. But one with fewer holes than the
            // maker that fits is more often another product with the same name.
            int most = products.Where(item => item.IsSame && item.IsOurMaker).Select(item => item.Candidate.Count)
                .DefaultIfEmpty().Max();
            foreach (var item in products.Where(item => item.IsSame))
            {
                item.Candidate.IsLikely = item.IsOurMaker || item.IsOnNvd && item.Candidate.Count >= most;
            }
            return products.OrderByDescending(item => item.Candidate.IsLikely).ThenByDescending(item => item.IsSame)
                .ThenByDescending(item => item.Hits).ThenByDescending(item => item.Candidate.Count)
                .Select(item => item.Candidate).Take(Most).ToList();
        }

        /// <summary>Microsoft Teams is also "Teams" by Microsoft, and "Microsoft Teams for Desktop".</summary>
        private static bool IsSame(CveClaim claim, string[] ours)
        {
            string plain = ForThisPc.Replace(claim.Product, "");
            return new[] { claim.Product, plain, claim.Vendor + plain }.Select(ProductName.Simplify)
                .Any(ours.Contains);
        }

        /// <summary>Git is made by git-scm, git_project and gitforwindows, and not by cygwin.</summary>
        private static bool IsOurMaker(string maker, string[] ours, string ourMaker)
        {
            // Nobody wrote down the maker, so nothing speaks against it.
            if (maker == "na") { return true; }
            return ours.Concat(new[] { ourMaker }).Where(name => name.Length > 2).Any(name => maker.Contains(name))
                || maker.Length > 2 && (ourMaker.Contains(maker) || ours.Any(name => name.StartsWith(maker)));
        }

        private static string GetTitle(IEnumerable<CveClaim> claims)
        {
            // The maker's own way of writing reads better than NVD's small letters.
            CveClaim best = claims.OrderBy(claim => claim.Source == CveClaim.Maker ? 0 : 1).First();
            string title = best.Product + " by " + best.Vendor;
            return title.Length <= 80 ? title : title.Substring(0, 77) + "...";
        }
    }
}
