using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Packaging.Files;

namespace Packaging.Installers
{
    public enum SignatureState { NotSigned, Valid, NotValid }

    /// <summary>Who signed a file, and whether Windows accepts the signature.</summary>
    public sealed class Signature
    {
        private const uint NoSignature = 0x800B0100;
        private const uint UnknownFileKind = 0x800B0003;
        private const uint NoWayToCheck = 0x800B0001;

        public SignatureState State { get; internal set; }
        public string Signer { get; internal set; } = "";

        public static Signature Read(string path)
        {
            uint result = Verify(LongPath.Extend(path));
            if (result == NoSignature || result == UnknownFileKind || result == NoWayToCheck)
            {
                return new Signature { State = SignatureState.NotSigned };
            }
            return new Signature
            {
                State = result == 0 ? SignatureState.Valid : SignatureState.NotValid,
                Signer = ReadSigner(path)
            };
        }

        private static string ReadSigner(string path)
        {
            try
            {
                if (StorePackage.IsName(path)) { return StorePackage.ReadSigner(path); }
                using (var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                {
                    return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
                }
            }
            catch (Exception error) when (error is CryptographicException || error is IOException
                || error is ArgumentException || error is InstallerException)
            {
                return "unknown";
            }
        }

        private static uint Verify(string path)
        {
            var file = new TrustFile { Size = (uint)Marshal.SizeOf(typeof(TrustFile)), Path = path };
            IntPtr filePointer = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(TrustFile)));
            try
            {
                Marshal.StructureToPtr(file, filePointer, fDeleteOld: false);
                var data = new TrustData
                {
                    Size = (uint)Marshal.SizeOf(typeof(TrustData)),
                    UiChoice = 2, // no window
                    RevocationChecks = 0, // works without a network connection
                    UnionChoice = 1, // a file
                    File = filePointer,
                    ProviderFlags = 0x1000 // only use what Windows already knows about certificates
                };
                // The standard check for signed programs and packages.
                var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            }
            finally
            {
                Marshal.DestroyStructure(filePointer, typeof(TrustFile));
                Marshal.FreeCoTaskMem(filePointer);
            }
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern uint WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct TrustFile
        {
            public uint Size;
            [MarshalAs(UnmanagedType.LPWStr)] public string Path;
            public IntPtr Handle;
            public IntPtr KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr PolicyData;
            public IntPtr SipData;
            public uint UiChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public IntPtr File;
            public uint StateAction;
            public IntPtr StateData;
            public IntPtr UrlReference;
            public uint ProviderFlags;
            public uint UiContext;
            public IntPtr SignatureSettings;
        }
    }
}
