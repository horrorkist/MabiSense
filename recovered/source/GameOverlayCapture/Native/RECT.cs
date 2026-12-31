namespace GameOverlayCapture.Native;

public struct RECT(int left, int top, int right, int bottom)
{
	public int Left = left;

	public int Top = top;

	public int Right = right;

	public int Bottom = bottom;

	public int Width => Right - Left;

	public int Height => Bottom - Top;
}
