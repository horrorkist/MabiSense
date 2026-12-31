using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace GameOverlayCapture.Native;

public static class NativeMethods
{
	public const uint LWA_ALPHA = 2u;

	public const int GWL_EXSTYLE = -20;

	public const int WS_EX_LAYERED = 524288;

	public const int WS_EX_TRANSPARENT = 32;

	public const int WS_EX_TOOLWINDOW = 128;

	public const int WS_EX_NOACTIVATE = 134217728;

	[DllImport("dwmapi.dll")]
	public static extern int DwmRegisterThumbnail(nint hwndDestination, nint hwndSource, out nint thumbnailId);

	[DllImport("dwmapi.dll")]
	public static extern int DwmUnregisterThumbnail(nint thumbnailId);

	[DllImport("dwmapi.dll")]
	public static extern int DwmUpdateThumbnailProperties(nint thumbnailId, ref DWM_THUMBNAIL_PROPERTIES properties);

	[DllImport("dwmapi.dll")]
	public static extern int DwmQueryThumbnailSourceSize(nint thumbnailId, out PSIZE size);

	[DllImport("user32.dll")]
	public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	public static extern int GetWindowText(nint hWnd, StringBuilder text, int count);

	[DllImport("user32.dll")]
	public static extern int GetWindowTextLength(nint hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	public static extern int GetClassName(nint hWnd, StringBuilder text, int count);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsWindowVisible(nint hWnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsWindow(nint hWnd);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool IsIconic(nint hWnd);

	[DllImport("user32.dll")]
	public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint hWnd);

	[DllImport("user32.dll")]
	public static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

	[DllImport("user32.dll")]
	public static extern bool GetWindowRect(nint hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool IsZoomed(nint hWnd);

	[DllImport("user32.dll")]
	public static extern bool GetClientRect(nint hWnd, out RECT rect);

	[DllImport("user32.dll")]
	public static extern bool GetCursorPos(out POINT point);

	[DllImport("user32.dll")]
	public static extern bool ScreenToClient(nint hWnd, ref POINT point);

	[DllImport("user32.dll")]
	public static extern bool ClientToScreen(nint hWnd, ref POINT point);

	[DllImport("user32.dll")]
	public static extern uint GetDpiForWindow(nint hWnd);

	[DllImport("user32.dll")]
	public static extern bool SetLayeredWindowAttributes(nint hWnd, uint crKey, byte bAlpha, uint dwFlags);

	public static nint GetWindowLongPtr(nint hWnd, int nIndex)
	{
		if (IntPtr.Size != 8)
		{
			return new IntPtr(GetWindowLong32(hWnd, nIndex));
		}
		return GetWindowLongPtr64(hWnd, nIndex);
	}

	public static nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong)
	{
		if (IntPtr.Size != 8)
		{
			return new IntPtr(SetWindowLong32(hWnd, nIndex, ((IntPtr)dwNewLong).ToInt32()));
		}
		return SetWindowLongPtr64(hWnd, nIndex, dwNewLong);
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowLong")]
	private static extern int GetWindowLong32(nint hWnd, int nIndex);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
	private static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);

	[DllImport("user32.dll", EntryPoint = "SetWindowLong")]
	private static extern int SetWindowLong32(nint hWnd, int nIndex, int dwNewLong);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
	private static extern nint SetWindowLongPtr64(nint hWnd, int nIndex, nint dwNewLong);

	public static List<(nint Handle, string Title, string ClassName)> GetTopLevelWindows()
	{
		List<(nint, string, string)> results = new List<(nint, string, string)>();
		EnumWindows(delegate(nint hWnd, nint _)
		{
			if (!IsWindowVisible(hWnd))
			{
				return true;
			}
			int windowTextLength = GetWindowTextLength(hWnd);
			if (windowTextLength == 0)
			{
				return true;
			}
			StringBuilder stringBuilder = new StringBuilder(windowTextLength + 1);
			GetWindowText(hWnd, stringBuilder, stringBuilder.Capacity);
			string text = stringBuilder.ToString();
			if (string.IsNullOrWhiteSpace(text))
			{
				return true;
			}
			StringBuilder stringBuilder2 = new StringBuilder(256);
			GetClassName(hWnd, stringBuilder2, stringBuilder2.Capacity);
			results.Add((hWnd, text, stringBuilder2.ToString()));
			return true;
		}, IntPtr.Zero);
		return results;
	}

	}
