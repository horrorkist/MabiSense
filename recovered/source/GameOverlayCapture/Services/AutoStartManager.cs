using System;
using Microsoft.Win32;

namespace GameOverlayCapture.Services;

public static class AutoStartManager
{
	private const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string ValueName = "MabiSense";
	private const string LegacyName = "GameOverlayCapture";

	public static bool IsEnabled()
	{
		using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
		return registryKey?.GetValue(ValueName) is string command &&
            command.Equals("\"" + Environment.ProcessPath + "\" --minimized", StringComparison.OrdinalIgnoreCase);
	}

	public static void SetEnabled(bool enabled)
	{
		using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
		if (enabled)
		{
			string? processPath = Environment.ProcessPath;
			if (string.IsNullOrEmpty(processPath))
			{
				throw new InvalidOperationException("실행 파일 경로를 확인할 수 없습니다.");
			}
			registryKey.SetValue(ValueName, "\"" + processPath + "\" --minimized");
			// Only replace the previous installation next to this executable.
			if (registryKey.GetValue(LegacyName) is string legacy)
			{
				foreach (var file in new[] { "GameOverlayCapture.exe", "GameOverlayCapture_v0.6.exe", "GameOverlayCapture_v0.7.exe" })
				{
					var oldPath = System.IO.Path.Combine(AppContext.BaseDirectory, file);
					if (legacy.Equals($"\"{oldPath}\" --minimized", StringComparison.OrdinalIgnoreCase))
					{
						registryKey.DeleteValue(LegacyName, throwOnMissingValue: false);
						break;
					}
				}
			}
		}
		else
		{
			registryKey.DeleteValue(ValueName, throwOnMissingValue: false);
		}
	}
}
