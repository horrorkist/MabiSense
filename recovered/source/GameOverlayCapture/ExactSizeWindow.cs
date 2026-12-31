using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;

namespace GameOverlayCapture;

public partial class ExactSizeWindow : Window, IComponentConnector
{
	private readonly double _aspectRatio;

	private bool _syncing;

	public int ResultWidthPx { get; private set; }

	public int ResultHeightPx { get; private set; }

	public ExactSizeWindow(int currentWidthPx, int currentHeightPx)
	{
		InitializeComponent();
		_aspectRatio = ((currentHeightPx > 0) ? ((double)currentWidthPx / (double)currentHeightPx) : 1.0);
		WidthTextBox.Text = Math.Max(1, currentWidthPx).ToString();
		HeightTextBox.Text = Math.Max(1, currentHeightPx).ToString();
	}

	private void WidthTextBox_TextChanged(object sender, TextChangedEventArgs e)
	{
		if (!_syncing && int.TryParse(WidthTextBox.Text, out var result) && result > 0)
		{
			_syncing = true;
			HeightTextBox.Text = Math.Max(1, (int)Math.Round((double)result / _aspectRatio)).ToString();
			_syncing = false;
		}
	}

	private void HeightTextBox_TextChanged(object sender, TextChangedEventArgs e)
	{
		if (!_syncing && int.TryParse(HeightTextBox.Text, out var result) && result > 0)
		{
			_syncing = true;
			WidthTextBox.Text = Math.Max(1, (int)Math.Round((double)result * _aspectRatio)).ToString();
			_syncing = false;
		}
	}

	private void Ok_Click(object sender, RoutedEventArgs e)
	{
		Apply();
	}

	private void Apply()
	{
		if (int.TryParse(WidthTextBox.Text, out var result) && result is > 0 and <= 16384 && int.TryParse(HeightTextBox.Text, out var result2) && result2 is > 0 and <= 16384)
		{
			ResultWidthPx = result;
			ResultHeightPx = result2;
			base.DialogResult = true;
			Close();
		}
	}

	private void Cancel_Click(object sender, RoutedEventArgs e)
	{
		base.DialogResult = false;
		Close();
	}

	private void Window_KeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key == Key.Escape)
		{
			base.DialogResult = false;
			Close();
		}
	}
}
