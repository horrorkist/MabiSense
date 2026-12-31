namespace GameOverlayCapture.Models;

public record RectData(int X, int Y, int Width, int Height)
{
	public RectData()
		: this(0, 0, 0, 0)
	{
	}
}
