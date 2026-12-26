using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MuLinuxLauncher.Services;

/// <summary>
/// Encrypts and decrypts MuMain config.ini credentials (EncryptedUsername)
/// using the exact platform-native formats expected by MuMain's GameConfig::DecryptSetting:
/// - Linux: SplitMix64 XOR stream cipher (mu_decrypt_legacy_blob fallback) over UTF-32LE + null terminator.
/// - Windows: DPAPI CryptProtectData (CurrentUser) over UTF-16LE + null terminator.
/// </summary>
public static class MuCredentialService
{
    private static readonly byte[] LinuxSalt = Encoding.ASCII.GetBytes("MuMain-credential-store-v1\0");

    public static string? EncryptUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return "";
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var plainBytes = Encoding.Unicode.GetBytes(username + "\0");
            var encrypted = ProtectWindowsDpapi(plainBytes);
            return encrypted != null ? Convert.ToHexString(encrypted) : null;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            var plainBytes = Encoding.UTF32.GetBytes(username + "\0");
            var encrypted = TransformLinuxLegacy(plainBytes);
            return Convert.ToHexString(encrypted);
        }

        return null;
    }

    public static string? TryDecryptUsername(string? hexValue)
    {
        if (string.IsNullOrWhiteSpace(hexValue))
        {
            return null;
        }

        byte[] blob;
        try
        {
            blob = Convert.FromHexString(hexValue.Trim());
        }
        catch
        {
            return null;
        }

        if (blob.Length == 0)
        {
            return null;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var plain = UnprotectWindowsDpapi(blob);
            if (plain == null || plain.Length < 2)
            {
                return null;
            }

            return Encoding.Unicode.GetString(plain).TrimEnd('\0');
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            // Only decrypt legacy SplitMix64 blobs (not v1 AES-GCM blobs from libsecret)
            if (blob.Length % 4 != 0)
            {
                return null;
            }

            var plain = TransformLinuxLegacy(blob);
            if (plain.Length < 4 || plain[^1] != 0 || plain[^2] != 0 || plain[^3] != 0 || plain[^4] != 0)
            {
                return null;
            }

            try
            {
                var decoded = Encoding.UTF32.GetString(plain).TrimEnd('\0');
                foreach (var c in decoded)
                {
                    if (c < 0x20 || c > 0x7E)
                    {
                        return null;
                    }
                }

                return decoded.Length > 0 ? decoded : null;
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static byte[] TransformLinuxLegacy(byte[] input)
    {
        var output = new byte[input.Length];
        Buffer.BlockCopy(input, 0, output, 0, input.Length);

        const ulong fnvPrime = 0x100000001b3UL;
        // Exact seed constant used in MuMain's mu_dpapi_detail::KeySeed()
        ulong state = 0x14650fb0739d0383UL;

        unchecked
        {
            foreach (var b in LinuxSalt)
            {
                state ^= b;
                state *= fnvPrime;
            }

            uint uid = GetLinuxUid();
            state ^= (byte)(uid & 0xFF);
            state *= fnvPrime;
            state ^= (byte)((uid >> 8) & 0xFF);
            state *= fnvPrime;
            state ^= (byte)((uid >> 16) & 0xFF);
            state *= fnvPrime;
            state ^= (byte)((uid >> 24) & 0xFF);
            state *= fnvPrime;

            try
            {
                if (File.Exists("/etc/machine-id"))
                {
                    var buf = new byte[64];
                    using var fs = File.OpenRead("/etc/machine-id");
                    var n = fs.Read(buf, 0, buf.Length);
                    for (int i = 0; i < n; i++)
                    {
                        state ^= buf[i];
                        state *= fnvPrime;
                    }
                }
            }
            catch
            {
                // Match MuMain behavior when /etc/machine-id cannot be opened
            }

            if (state == 0)
            {
                state = 0x9e3779b97f4a7c15UL;
            }

            for (int offset = 0; offset < output.Length; offset += 8)
            {
                state += 0x9e3779b97f4a7c15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
                z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
                z ^= z >> 31;

                int remaining = Math.Min(8, output.Length - offset);
                for (int j = 0; j < remaining; j++)
                {
                    output[offset + j] ^= (byte)((z >> (j * 8)) & 0xFF);
                }
            }
        }

        return output;
    }

    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint LibcGetUid();

    private static uint GetLinuxUid()
    {
        try
        {
            return LibcGetUid();
        }
        catch
        {
            return 1000;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[]? ProtectWindowsDpapi(byte[] plainBytes)
    {
        var inputBlob = new DataBlob
        {
            cbData = plainBytes.Length,
            pbData = Marshal.AllocHGlobal(plainBytes.Length)
        };
        var outputBlob = default(DataBlob);

        try
        {
            Marshal.Copy(plainBytes, 0, inputBlob.pbData, plainBytes.Length);
            if (!CryptProtectData(ref inputBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outputBlob))
            {
                return null;
            }

            var result = new byte[outputBlob.cbData];
            Marshal.Copy(outputBlob.pbData, result, 0, outputBlob.cbData);
            return result;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (inputBlob.pbData != IntPtr.Zero)
                Marshal.FreeHGlobal(inputBlob.pbData);
            if (outputBlob.pbData != IntPtr.Zero)
                LocalFree(outputBlob.pbData);
        }
    }

    private static byte[]? UnprotectWindowsDpapi(byte[] cipherBytes)
    {
        var inputBlob = new DataBlob
        {
            cbData = cipherBytes.Length,
            pbData = Marshal.AllocHGlobal(cipherBytes.Length)
        };
        var outputBlob = default(DataBlob);

        try
        {
            Marshal.Copy(cipherBytes, 0, inputBlob.pbData, cipherBytes.Length);
            if (!CryptUnprotectData(ref inputBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out outputBlob))
            {
                return null;
            }

            var result = new byte[outputBlob.cbData];
            Marshal.Copy(outputBlob.pbData, result, 0, outputBlob.cbData);
            return result;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (inputBlob.pbData != IntPtr.Zero)
                Marshal.FreeHGlobal(inputBlob.pbData);
            if (outputBlob.pbData != IntPtr.Zero)
                LocalFree(outputBlob.pbData);
        }
    }
}
