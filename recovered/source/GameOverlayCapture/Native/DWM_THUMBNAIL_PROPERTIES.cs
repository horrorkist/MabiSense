using System.Runtime.InteropServices;

namespace GameOverlayCapture.Native;

public struct DWM_THUMBNAIL_PROPERTIES
{
	public int dwFlags;

	public RECT rcDestination;

	public RECT rcSource;

	public byte opacity;

	[MarshalAs(UnmanagedType.Bool)]
	public bool fVisible;

	[MarshalAs(UnmanagedType.Bool)]
	public bool fSourceClientAreaOnly;
}
