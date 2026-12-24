using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LocalModelStudio.Downloads
{
    internal static class HashVerifier
    {
        private static readonly Guid WinTrustActionGenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        private const uint WtdUiNone = 2;
        private const uint WtdRevokeNone = 0;
        private const uint WtdChoiceFile = 1;
        private const uint WtdStateActionVerify = 1;
        private const uint WtdStateActionClose = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, IntPtr pWVTData);

        public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true))
            using (var hash = SHA256.Create())
            {
                var buffer = new byte[1024 * 1024];
                int read;
                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                    hash.TransformBlock(buffer, 0, read, buffer, 0);
                hash.TransformFinalBlock(new byte[0], 0, 0);
                var text = new StringBuilder(64);
                foreach (var value in hash.Hash) text.Append(value.ToString("x2"));
                return text.ToString();
            }
        }

        public static async Task VerifyAsync(string path, string expected, CancellationToken cancellationToken)
        {
            var actual = await ComputeSha256Async(path, cancellationToken);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 校验失败。期望 " + expected + "，实际 " + actual + "。");
        }

        public static void VerifyAuthenticodePublisher(string filePath, string expectedPublisherKeyword)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException("待校验签名的安装程序不存在。", filePath);

            var fullPath = Path.GetFullPath(filePath);
            var status = VerifyWinTrust(fullPath);
            if (status != 0)
            {
                throw new InvalidDataException("官方安装程序数字签名校验失败（错误码 0x" + status.ToString("X8") + "），已拒绝执行。");
            }

            if (!string.IsNullOrWhiteSpace(expectedPublisherKeyword))
            {
                string subject;
                try
                {
                    using (var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(fullPath)))
                    {
                        subject = cert.Subject ?? "";
                    }
                }
                catch (Exception ex)
                {
                    throw new InvalidDataException("无法读取安装程序发布者证书：" + ex.Message, ex);
                }

                if (subject.IndexOf(expectedPublisherKeyword, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    throw new InvalidDataException("安装程序签名发布者不匹配，期望包含 " + expectedPublisherKeyword + "，实际为：" + subject);
                }
            }
        }

        private static uint VerifyWinTrust(string fullPath)
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),
                pcwszFilePath = fullPath,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };

            var fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            var trustDataPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WINTRUST_DATA)));
            try
            {
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    pPolicyCallbackData = IntPtr.Zero,
                    pSIPClientData = IntPtr.Zero,
                    dwUIChoice = WtdUiNone,
                    fdwRevocationChecks = WtdRevokeNone,
                    dwUnionChoice = WtdChoiceFile,
                    pFile = fileInfoPtr,
                    dwStateAction = WtdStateActionVerify,
                    hWVTStateData = IntPtr.Zero,
                    pwszURLReference = IntPtr.Zero,
                    dwProvFlags = 0,
                    dwUIContext = 0,
                    pSignatureSettings = IntPtr.Zero
                };
                Marshal.StructureToPtr(data, trustDataPtr, false);

                var result = WinVerifyTrust(IntPtr.Zero, WinTrustActionGenericVerifyV2, trustDataPtr);
                var after = (WINTRUST_DATA)Marshal.PtrToStructure(trustDataPtr, typeof(WINTRUST_DATA));
                if (after.hWVTStateData != IntPtr.Zero)
                {
                    after.dwStateAction = WtdStateActionClose;
                    Marshal.StructureToPtr(after, trustDataPtr, false);
                    WinVerifyTrust(IntPtr.Zero, WinTrustActionGenericVerifyV2, trustDataPtr);
                }
                return result;
            }
            finally
            {
                Marshal.FreeCoTaskMem(fileInfoPtr);
                Marshal.FreeCoTaskMem(trustDataPtr);
            }
        }
    }
}
