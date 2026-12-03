using DH.Pipe.Core.Fitting;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.AutoCAD.ApplicationServices;
using DH.Grading.Civil;
using DH.Pipe.Core.Draw;
using DH.Pipe.Core.Model;
using DH.Pipe.Core.Quantity;
using DH.Pipe.Core.Section;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace DH.Pipe.Civil;

// PipePanel 의 한 부분: 지장물
internal sealed partial class PipePanel : UserControl
{
    /// <summary>지장물 SHP 파일을 고른다 — 칸 이름을 읽어 «관경 칸 · 깊이 칸» 목록에 넣는다(흔한 이름이면 미리 고른다).</summary>
    private void PickShp()
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "SHP (*.shp)|*.shp", Title = "지하시설물 SHP 고르기" };
            if (dlg.ShowDialog() != true) return;
            SetShp(dlg.FileName, DH.Pipe.Core.Export.ShapeFile.ReadFields(dlg.FileName));
        }
        catch (System.Exception ex) { _shpName.Text = "원인: " + ex.Message; PipeLog.Line("[SHP] 고르기 실패 — " + ex.Message); }
    }

    /// <summary>고른 SHP 를 창에 올린다(화면 밖 그리기 도구도 쓴다).</summary>
    internal void SetShp(string path, IReadOnlyList<string> fields)
    {
        _shpPath = path;
        _shpName.Text = System.IO.Path.GetFileName(path) + $" · 칸 {fields.Count}개";
        foreach (var (combo, hints) in new[] { (_shpDia, new[] { "관경", "구경", "관구경", "DIA", "DIP", "PIP_DIP", "SIZE" }), (_shpDep, new[] { "심도", "깊이", "토피", "DEP", "PIP_DEP", "DEPTH" }) })
        {
            combo.Items.Clear();
            combo.Items.Add("(없음 — 위 제원)");
            foreach (string f in fields) combo.Items.Add(f);
            int hit = 0;
            for (int i = 0; i < fields.Count && hit == 0; i++)
                if (hints.Any(h => fields[i].Contains(h, StringComparison.OrdinalIgnoreCase))) hit = i + 1;
            combo.SelectedIndex = hit;
        }
        _shpGo.IsEnabled = true;
    }

    /// <summary>지장물 크기 칸 — 구조물이면 폭 × 높이 · 아니면 관경.</summary>
    private void ObstShape()
    {
        if (_oRound.Children.Count == 0)
        {
            _oRound.Children.Add(Lab("관경")); _oRound.Children.Add(_oDia); _oRound.Children.Add(Lab("mm"));
            _oBox.Children.Add(Lab("폭")); _oBox.Children.Add(_oW); _oBox.Children.Add(Lab("높이")); _oBox.Children.Add(_oH); _oBox.Children.Add(Lab("m"));
        }
        bool box = _oKind.SelectedIndex == 6;
        _oRound.Visibility = box ? Visibility.Collapsed : Visibility.Visible;
        _oBox.Visibility = box ? Visibility.Visible : Visibility.Collapsed;
    }
}
