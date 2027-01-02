using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Packaging.Installers;
using Xunit;

namespace Packaging.Tests
{
    /// <summary>Packages in Store format, made here with a certificate that only this test knows.</summary>
    public class StorePackageTests : TemporaryFolder
    {
        private const string Manifest = "<Package xmlns=\"urn:sample\">"
            + "<Identity Name=\"Sample.App\" Version=\"1.2.3.4\" /></Package>";

        /// <summary>A signature over three letters, by a made-up maker whose key was thrown away.</summary>
        private const string Signature = ""
            + "UEtDWDCCA1QGCSqGSIb3DQEHAqCCA0UwggNBAgEBMQ0wCwYJYIZIAWUDBAIBMBIGCSqGSIb3DQEHAaAFBANhYmOgggIuMIICKj"
            + "CCAZOgAwIBAgIUPLthWuW0dCMNV5KOnYFA8r9vJp4wDQYJKoZIhvcNAQELBQAwJzEOMAwGA1UECgwFT3RoZXIxFTATBgNVBAMM"
            + "DFNhbXBsZSBNYWtlcjAeFw0yNzAxMDExMTIwMzhaFw0zNjEyMjkxMTIwMzhaMCcxDjAMBgNVBAoMBU90aGVyMRUwEwYDVQQDDA"
            + "xTYW1wbGUgTWFrZXIwgZ8wDQYJKoZIhvcNAQEBBQADgY0AMIGJAoGBAOYY6nb9l0HU2BIPed0By/f61+LBSpPGiTqwXWBagEhY"
            + "8/XBt5oQ0j/c2gfYehr0G5xh91aigMSLAvzGraaZ+7vvxbJKNMoClFlnA4BvzoyWKsmMFbpEYQCvdmECBUpufIH4zjtrMPQD0I"
            + "mDx8qKJ92i18+FQmuzBFTearYEkuuDAgMBAAGjUzBRMB0GA1UdDgQWBBRE7vqD9VjCa7JWGUW517yx53IGKjAfBgNVHSMEGDAW"
            + "gBRE7vqD9VjCa7JWGUW517yx53IGKjAPBgNVHRMBAf8EBTADAQH/MA0GCSqGSIb3DQEBCwUAA4GBAF71seZQ76D4J8evFVfRk/"
            + "mLH1T1SBXhmf66g2WZmMowq2j884XalK2z8BbW4ObzcEUg/eZP11zEcKmOe/z0PtcwYKwBq1EWHf1TXFUV36aP7byMfoCGk7bp"
            + "oMMQQoSaNsHaC2+dFVldeZkg/eCfzj/zOXK7dFgiCHFHtv/3EyOsMYHmMIHjAgEBMD8wJzEOMAwGA1UECgwFT3RoZXIxFTATBg"
            + "NVBAMMDFNhbXBsZSBNYWtlcgIUPLthWuW0dCMNV5KOnYFA8r9vJp4wCwYJYIZIAWUDBAIBMA0GCSqGSIb3DQEBAQUABIGAoVVr"
            + "mY7MX//JRT4e+QkZWJVNPasmt0D1DFL/laz/YD2dbLgJSSnbV1UJyy+P8eNOjUcj2a9DJJ5bsaUR2g+0n9HvTQQPzZ8MekEqAx"
            + "nPZlI5rh91NH/5G7v2zTIgH9zOr21xaglMQ9W10ww/kCYvF2uYWZt8Xf/VV2PL9xKToUc=";

        private string WritePackage(string manifest, byte[] signature)
        {
            string path = Path.Combine(Root, "sample.msix");
            File.Delete(path);
            using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Add(archive, "AppxManifest.xml", Encoding.UTF8.GetBytes(manifest));
                if (signature != null) { Add(archive, "AppxSignature.p7x", signature); }
            }
            return path;
        }

        private static void Add(ZipArchive archive, string name, byte[] data)
        {
            using (Stream stream = archive.CreateEntry(name).Open()) { stream.Write(data, 0, data.Length); }
        }

        [Fact]
        public void Reads_the_name_and_the_version()
        {
            StorePackage found = StorePackage.Read(WritePackage(Manifest, null));
            Assert.Equal("Sample.App 1.2.3.4", found.Name + " " + found.Version);
        }

        [Fact]
        public void Reads_who_signed_it()
        {
            string path = WritePackage(Manifest, Convert.FromBase64String(Signature));
            Assert.Equal("Sample Maker", StorePackage.ReadSigner(path));
        }

        [Theory]
        [InlineData("<Package><Other /></Package>")]
        [InlineData("<Package><Identity Name='Sample.App' Version='new' /></Package>")]
        [InlineData("<Package>")]
        [InlineData("<!DOCTYPE a [ <!ENTITY b SYSTEM 'file:///c:/x'> ]><Package><Identity Name='a' Version='1.0' />"
            + "</Package>")]
        public void Refuses_a_package_that_it_can_not_read(string manifest)
        {
            string path = WritePackage(manifest, null);
            Assert.Contains("sample.msix is damaged", Assert.Throws<InstallerException>(() => StorePackage.Read(path))
                .Message);
        }

        [Fact]
        public void Does_not_name_a_signer_without_a_good_signature()
        {
            foreach (byte[] signature in new[] { null, Encoding.ASCII.GetBytes("PKCX and nothing useful") })
            {
                string path = WritePackage(Manifest, signature);
                Assert.Throws<InstallerException>(() => StorePackage.ReadSigner(path));
            }
            File.WriteAllText(Path.Combine(Root, "text.msix"), "text");
            Assert.Throws<InstallerException>(() => StorePackage.Read(Path.Combine(Root, "text.msix")));
        }
    }
}
