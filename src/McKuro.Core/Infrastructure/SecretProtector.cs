using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace McKuro.Core.Infrastructure;

/// <summary>
/// 设置文件中敏感字段(token / 手机号 / 设备号 / 登录数据)的落盘加密。
/// <para>
/// Windows: DPAPI (CurrentUser 作用域)，密文形如 <c>dpapi:v1:&lt;base64&gt;</c>；
/// macOS / Linux: AES-256-GCM，密文形如 <c>aesgcm:v1:&lt;base64&gt;</c>（主密钥优先存 OS Keychain / libsecret，
/// 无桌面钥匙串时回退到 0600 私有密钥文件）。
/// </para>
/// <para>
/// 兼容旧数据：读取时不带已知前缀的值按明文原样返回，下次保存自动转为密文；
/// 解密失败返回空串并递增失败计数，绝不抛异常以免破坏整个 settings.json 反序列化。
/// </para>
/// </summary>
internal static class SecretProtector
{
    internal const string DpapiPrefix = "dpapi:v1:";
    internal const string AesGcmPrefix = "aesgcm:v1:";

    private const int AesNonceSize = 12;
    private const int AesTagSize = 16;
    private const int MasterKeySize = 32;

    [ThreadStatic] private static int _unprotectFailures;
    [ThreadStatic] private static int _protectFailures;

    private static readonly object KeyGate = new();
    private static byte[]? _cachedMasterKey;

    /// <summary>仅供单测注入自定义 32 字节主密钥，使 Windows 测试机也能离线验证 aesgcm:v1 完整路径。</summary>
    internal static Func<byte[]>? MasterKeyProviderOverride { get; set; }

    internal static int TakeUnprotectFailures()
    {
        var n = _unprotectFailures;
        _unprotectFailures = 0;
        return n;
    }

    internal static int TakeProtectFailures()
    {
        var n = _protectFailures;
        _protectFailures = 0;
        return n;
    }

    internal static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)
            || plain.StartsWith(DpapiPrefix, StringComparison.Ordinal)
            || plain.StartsWith(AesGcmPrefix, StringComparison.Ordinal))
        {
            return plain;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                var cipher = Dpapi.Protect(Encoding.UTF8.GetBytes(plain));
                return DpapiPrefix + Convert.ToBase64String(cipher);
            }
            catch
            {
                _protectFailures++;
                return plain;
            }
        }

        return ProtectWithAesGcm(plain);
    }

    internal static string ProtectWithAesGcm(string plain)
    {
        if (string.IsNullOrEmpty(plain)
            || plain.StartsWith(DpapiPrefix, StringComparison.Ordinal)
            || plain.StartsWith(AesGcmPrefix, StringComparison.Ordinal))
        {
            return plain;
        }

        try
        {
            var key = GetMasterKey();
            var plainBytes = Encoding.UTF8.GetBytes(plain);
            var combined = new byte[AesNonceSize + AesTagSize + plainBytes.Length];
            var nonce = combined.AsSpan(0, AesNonceSize);
            var tag = combined.AsSpan(AesNonceSize, AesTagSize);
            var cipher = combined.AsSpan(AesNonceSize + AesTagSize);

            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key, AesTagSize);
            aes.Encrypt(nonce, plainBytes, cipher, tag);
            return AesGcmPrefix + Convert.ToBase64String(combined);
        }
        catch
        {
            _protectFailures++;
            return plain;
        }
    }

    internal static string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return stored;
        }

        if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            if (!OperatingSystem.IsWindows())
            {
                _unprotectFailures++;
                return "";
            }
            try
            {
                var cipher = Convert.FromBase64String(stored[DpapiPrefix.Length..]);
                return Encoding.UTF8.GetString(Dpapi.Unprotect(cipher));
            }
            catch
            {
                _unprotectFailures++;
                return "";
            }
        }

        if (stored.StartsWith(AesGcmPrefix, StringComparison.Ordinal))
        {
            try
            {
                var combined = Convert.FromBase64String(stored[AesGcmPrefix.Length..]);
                if (combined.Length < AesNonceSize + AesTagSize)
                {
                    _unprotectFailures++;
                    return "";
                }

                var key = GetMasterKey();
                var nonce = combined.AsSpan(0, AesNonceSize);
                var tag = combined.AsSpan(AesNonceSize, AesTagSize);
                var cipher = combined.AsSpan(AesNonceSize + AesTagSize);
                var plain = new byte[cipher.Length];

                using var aes = new AesGcm(key, AesTagSize);
                aes.Decrypt(nonce, cipher, tag, plain);
                return Encoding.UTF8.GetString(plain);
            }
            catch
            {
                _unprotectFailures++;
                return "";
            }
        }

        return stored;
    }

    private static byte[] GetMasterKey()
    {
        if (MasterKeyProviderOverride is { } provider)
        {
            return provider();
        }

        if (_cachedMasterKey is { Length: MasterKeySize } cached)
        {
            return cached;
        }

        lock (KeyGate)
        {
            if (_cachedMasterKey is { Length: MasterKeySize } again)
            {
                return again;
            }

            var resolved = TryLoadOrCreateOsKeychainKey() ?? LoadOrCreateFallbackKey();
            _cachedMasterKey = resolved;
            return resolved;
        }
    }

    private static byte[]? TryLoadOrCreateOsKeychainKey()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                var existing = RunCommand("/usr/bin/security", "find-generic-password -s com.mckuro.launcher.masterkey -a masterkey -w");
                if (TryDecodeHexKey(existing, out var decoded))
                {
                    return decoded;
                }

                var generated = RandomNumberGenerator.GetBytes(MasterKeySize);
                var hex = Convert.ToHexStringLower(generated);
                if (RunCommandOk("/usr/bin/security", $"add-generic-password -U -s com.mckuro.launcher.masterkey -a masterkey -w {hex}"))
                {
                    return generated;
                }
            }
            else if (OperatingSystem.IsLinux())
            {
                var existing = RunCommand("secret-tool", "lookup service mckuro user masterkey");
                if (TryDecodeHexKey(existing, out var decoded))
                {
                    return decoded;
                }

                var generated = RandomNumberGenerator.GetBytes(MasterKeySize);
                var hex = Convert.ToHexStringLower(generated);
                if (RunCommandOk("secret-tool", "store --label=\"McKuro Master Key\" service mckuro user masterkey", stdin: hex))
                {
                    return generated;
                }
            }
        }
        catch
        {
            // 无钥匙串服务或无头环境，回退 0600 本地密钥文件
        }

        return null;
    }

    private static bool TryDecodeHexKey(string? text, out byte[] key)
    {
        key = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.Length != MasterKeySize * 2)
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromHexString(trimmed);
            if (bytes.Length == MasterKeySize)
            {
                key = bytes;
                return true;
            }
        }
        catch
        {
        }
        return false;
    }

    private static string? RunCommand(string fileName, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        if (p is null)
        {
            return null;
        }

        _ = p.StandardError.ReadToEndAsync();
        var stdout = p.StandardOutput.ReadToEnd();
        return p.WaitForExit(5000) && p.ExitCode == 0 ? stdout : null;
    }

    private static bool RunCommandOk(string fileName, string arguments, string? stdin = null)
    {
        using var p = Process.Start(new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        if (p is null)
        {
            return false;
        }

        _ = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        if (stdin is not null)
        {
            p.StandardInput.Write(stdin);
            p.StandardInput.Close();
        }
        return p.WaitForExit(5000) && p.ExitCode == 0;
    }

    private static byte[] LoadOrCreateFallbackKey()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "McKuro",
            "master.key");
        if (File.Exists(path))
        {
            var existing = File.ReadAllBytes(path);
            if (existing.Length == MasterKeySize)
            {
                return existing;
            }
        }

        var key = RandomNumberGenerator.GetBytes(MasterKeySize);
        AtomicFile.WriteAllBytes(path, key, privateMode: true);
        return key;
    }

    /// <summary>
    /// crypt32 DPAPI 的最小 P/Invoke 封装。
    /// 全部参数都是可直接传递的(blittable)类型:DllImport 无需运行时封送,AOT 友好,也不需要 AllowUnsafeBlocks。
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static class Dpapi
    {
        private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int CryptProtectData(
            ref DataBlob pDataIn,
            IntPtr szDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        internal static byte[] Protect(byte[] data) => Transform(data, protect: true);

        internal static byte[] Unprotect(byte[] data) => Transform(data, protect: false);

        private static byte[] Transform(byte[] data, bool protect)
        {
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            var output = default(DataBlob);
            try
            {
                var input = new DataBlob { cbData = data.Length, pbData = pin.AddrOfPinnedObject() };
                var ok = protect
                    ? CryptProtectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output);
                if (ok == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }

                var result = new byte[output.cbData];
                if (output.cbData > 0)
                {
                    Marshal.Copy(output.pbData, result, 0, output.cbData);
                }
                return result;
            }
            finally
            {
                pin.Free();
                if (output.pbData != IntPtr.Zero)
                {
                    LocalFree(output.pbData);
                }
            }
        }
    }
}

/// <summary>
/// 敏感字符串字段的 JSON 转换器:写入时加密(见 <see cref="SecretProtector"/>),读取时解密;
/// 旧版明文值直接读入,下次保存即转为密文。
/// <para>以 <c>[JsonConverter(typeof(ProtectedStringConverter))]</c> 标在属性上,源生成的
/// <c>SettingsJsonContext</c> 会直接实例化它(无反射,AOT 可用)。</para>
/// </summary>
public sealed class ProtectedStringConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => SecretProtector.Unprotect(reader.GetString() ?? "");

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(SecretProtector.Protect(value ?? ""));
}
