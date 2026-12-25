using System;
using System.Security.Cryptography;
using System.Text;

namespace VideoBatchMerger.Security
{
	/// <summary>
	/// 使用 Windows 原生 DPAPI (CurrentUser) 对本地存储的敏感凭据（OAuth Token / ClientSecret / API Key）进行静态加密。
	/// 兼容旧版明文配置：读取时自动识别 "dpapi:" 前缀，明文可直接读取并在下次保存时无感升级为密文。
	/// </summary>
	internal static class LocalSecretProtector
	{
		private const string Prefix = "dpapi:";
		private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VideoBatchStudio.LocalSecret.v1");

		public static string Protect(string plaintext)
		{
			if (string.IsNullOrWhiteSpace(plaintext)) return string.Empty;
			if (plaintext.StartsWith(Prefix, StringComparison.Ordinal)) return plaintext;
			try
			{
				byte[] raw = Encoding.UTF8.GetBytes(plaintext);
				byte[] cipher = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
				return Prefix + Convert.ToBase64String(cipher);
			}
			catch
			{
				return plaintext;
			}
		}

		public static string Unprotect(string stored)
		{
			if (string.IsNullOrWhiteSpace(stored)) return string.Empty;
			if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
			try
			{
				byte[] cipher = Convert.FromBase64String(stored.Substring(Prefix.Length));
				byte[] raw = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
				return Encoding.UTF8.GetString(raw);
			}
			catch
			{
				return string.Empty;
			}
		}
	}
}
