using System.ComponentModel;
using System.Windows;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture.ViewModels;

public sealed class LayerRow(Layer item, OverlayManager manager) : INotifyPropertyChanged
{
    public Layer Item => item;
    public Layer Root => manager.Root(item);
    public string Name => item.Label;
    public string Icon => item.IsGroup ? "\uE8B3" : "\uE91B";
    public Thickness Indent => new(Root == item ? 0 : 26,0,0,0);
    public string Status => manager.Status(item);
    public string StatusBrush => Status switch
    {
        "연결됨" => "#08756C",
        "연결 대기" or "캡처 재시도" => "#985215",
        _ => "#566B80"
    };
    public string Lock => Root.Locked ? "잠금" : "편집";
    public string Detail => item.IsGroup ? $"그룹  ·  {item.Members.Count}개  ·  {item.Columns}열  ·  {item.CellSize}px"
        : $"{item.SourceRect.Width} × {item.SourceRect.Height}   ·   {item.TargetWindowTitle}";
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Refresh() => PropertyChanged?.Invoke(this,new(null));
}
