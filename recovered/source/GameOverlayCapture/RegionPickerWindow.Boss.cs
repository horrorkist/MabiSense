using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;
using RectI=System.Windows.Int32Rect;

namespace GameOverlayCapture;

public partial class RegionPickerWindow
{
    private readonly BossAreaFinder? finder;
    private AreaCandidate[] candidates=[];
    private CancellationTokenSource? refine;
    private bool Refining=>refine is {IsCancellationRequested:false};
    private bool scanned;
    private RectI? AutoPreview=>finder!=null && manual==null && !invalid && Suggest.IsChecked==true ? hover : null;
    private RectI? SelectedName=>Suggest.IsChecked==true ? candidates.FirstOrDefault(c=>c.Box==Selected)?.NameBox : null;
    internal HealthRegion? BossResult=>Result is {} hp && source!=null
        ? new(hp,source.PixelWidth,source.PixelHeight,SelectedName is RectI r ? new(r.X,r.Y,r.Width,r.Height) : null)
        : null;

    internal RegionPickerWindow(Target target,BossAreaFinder finder) : this(target,false)
    {
        this.finder=finder;
        PickerHeading.Text="보스 이름 · 체력 영역 지정";
        Confirm.Content="이 영역 사용";
        Square.Visibility=Visibility.Collapsed;
        Suggest.Content="체력 영역 자동 추천";
        Purpose.Text="확정 후 판독 테스트";
        Shortcuts.Text="드래그  체력바 선택    ·    Tab  영역 비교    ·    Enter  확정";
    }

    private RectI? SuggestAt(int x,int y,RectI? selection) => finder==null
        ? detector?.Suggest(x,y,selection,IsSquare)
        : BossAreaFinder.Near(candidates,x,y,selection)?.Box;

    private async Task ScanBossAsync(BitmapSource image,CancellationToken token)
    {
        var results=await Task.Run(()=>finder!.FindAsync(image,token),token);
        if(token.IsCancellationRequested) return;
        candidates=results.Concat(candidates).DistinctBy(c=>c.Box).ToArray();
        scanned=true;
        if(invalid) return;
        if(Suggest.IsChecked==true && candidates.Length>0)
        {
            if(manual is RectI box)
            {
                var close=SuggestAt(box.X+box.Width/2,box.Y+box.Height/2,box);
                if(close!=box && suggestion==null) suggestion=close;
            }
            else if(drag==null) hover=candidates[0].Box;
        }
        Paint();
    }

    // Use a verified right-hand percentage immediately. Tab restores the drag.
    private void ApplyBossCandidate(RectI box,AreaCandidate? candidate)
    {
        if(candidate==null || candidate.Box==box) return;
        suggestion=candidate.Box;
        applied=candidate.FromBar || (box.Width>=4*box.Height && box.Width>=2*candidate.Box.Width &&
            candidate.Box.X>=box.X+box.Width/2 && (candidate.Text.EndsWith('%') || candidate.Text.EndsWith('％')));
    }

    // Refine the completed drag, never every mouse move.
    private async void RefineBoss(RectI box)
    {
        if(source==null || finder==null || box.Width<5 || box.Height<5 || box==hover ||
           candidates.Any(c=>c.Box==box)) return;
        refine?.Cancel();
        var cached=BossAreaFinder.Near(candidates.Where(c=>c.FromBar).ToArray(),box.X+box.Width/2,box.Y+box.Height/2,box);
        if(cached!=null)
        {
            ApplyBossCandidate(box,cached);
            Paint();
            return;
        }
        using var request=new CancellationTokenSource();
        refine=request;
        var image=source;
        var region=BossAreaFinder.Expand(box,12,8,image.PixelWidth,image.PixelHeight);
        bool failed=false;
        Paint();
        try
        {
            var results=await Task.Run(()=>finder.FindAsync(image,request.Token,region),request.Token);
            if(request.IsCancellationRequested || manual!=box || invalid || Suggest.IsChecked!=true) return;
            candidates=results.Concat(candidates).DistinctBy(c=>c.Box).ToArray();
            var close=BossAreaFinder.Near(results,box.X+box.Width/2,box.Y+box.Height/2,box);
            ApplyBossCandidate(box,close);
        }
        catch(OperationCanceledException) when(request.IsCancellationRequested) {}
        catch(Exception) { failed=true; }
        finally
        {
            if(refine==request)
            {
                refine=null;
                if(!request.IsCancellationRequested && !invalid)
                {
                    Paint();
                    if(failed) Hint.Text="부분 분석 실패 · 직접 지정할 수 있습니다.";
                }
            }
        }
    }

    private void PaintBoss()
    {
        if(finder==null) return;
        Status.Text=source==null ? "대상 창을 불러오는 중입니다." :
            "체력바 전체를 드래그하면 왼쪽 이름과 오른쪽 체력을 함께 찾습니다.";
        NameCrop.Source=source!=null && SelectedName is RectI label ? new CroppedBitmap(source,label) : null;
        NameCrop.Visibility=NameCrop.Source==null ? Visibility.Collapsed : Visibility.Visible;
        if(SelectedName is RectI nameBox) Outline(nameBox,true);
        Confirm.Content="이 영역 사용";
        Compare.Visibility=Visibility.Collapsed;
        if(Suggest.IsChecked!=true) { Status.Text="숫자와 % 또는 현재 / 최대 체력만 드래그하세요."; Hint.Text="직접 지정 모드입니다."; return; }
        if(AutoPreview is RectI preview)
        {
            int index=Array.FindIndex(candidates,c=>c.Box==preview);
            if(index<0) return;
            Hint.Text=candidates[index].FromBar ? candidates[index].Caption+"\nEnter로 이름과 체력을 확정하세요." :
                $"추천 {index+1} / {candidates.Length}    ·    {candidates[index].Text}\n확인 후 Enter로 확정하세요.";
            Compare.IsEnabled=candidates.Length>1;
            if(Compare.IsEnabled) Compare.Visibility=Visibility.Visible;
            Compare.Content="다음 후보   Tab";
            Confirm.Content="추천 영역 사용";
            return;
        }
        if(suggestion!=null) Compare.Visibility=Visibility.Visible;
        var match=candidates.FirstOrDefault(c=>c.Box==(applied ? Selected : suggestion??manual));
        if(Refining)
        {
            Confirm.IsEnabled=Compare.IsEnabled=false;
            Hint.Text="드래그한 범위에서 체력 수치를 찾고 있습니다.";
        }
        else if(SelectedName!=null && match!=null) Hint.Text=match.Caption+
            (suggestion!=null ? "\nTab으로 원래 영역과 비교하세요." : "\nEnter로 이름과 체력을 확정하세요.");
        else if(match!=null) Hint.Text=(applied || match.Box==manual ? "선택한 글자" : "추천 글자")+"   ·   "+match.Caption+
            (suggestion!=null ? "\nTab으로 원래 영역과 비교하세요." : "\nEnter로 확정하세요.");
        else if(analysisFailed) Hint.Text="자동 분석에 실패했습니다. 직접 드래그하세요.";
        else if(!scanned) Hint.Text="화면에서 글자를 찾고 있습니다. 직접 지정도 가능합니다.";
        else if(manual!=null) Hint.Text="직접 지정한 영역입니다. 확정 후 판독 결과를 확인하세요.";
        else Hint.Text="체력바 전체 또는 체력 숫자 주위를 드래그하세요.";
    }
}
