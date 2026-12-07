"""한글(HWP) 자동화 도우미."""
import win32com.client as win32


class Hwp:
    def __init__(self, visible=False):
        self.h = win32.Dispatch('HWPFrame.HwpObject')
        try:
            self.h.RegisterModule('FilePathCheckDLL', 'FilePathCheckerModule')
        except Exception:
            pass
        self.h.XHwpWindows.Item(0).Visible = visible
        self.a = self.h.HAction
        self.p = self.h.HParameterSet

    def run(self, *acts):
        for a in acts:
            self.h.Run(a)

    def mm(self, v):
        return self.h.MiliToHwpUnit(v)

    # 찾기: 문서 처음부터(또는 현재 위치부터) 앞으로
    def find(self, text, from_top=False):
        if from_top:
            self.run('MoveDocBegin')
        ps = self.p.HFindReplace
        self.a.GetDefault('RepeatFind', ps.HSet)
        ps.FindString = text
        ps.Direction = self.h.FindDir('Forward')
        ps.IgnoreMessage = 1
        ps.FindType = 1
        ps.WholeWordOnly = 0
        return bool(self.a.Execute('RepeatFind', ps.HSet))

    def text(self, t):
        ps = self.p.HInsertText
        self.a.GetDefault('InsertText', ps.HSet)
        ps.Text = t
        self.a.Execute('InsertText', ps.HSet)

    def para(self, n=1):
        for _ in range(n):
            self.run('BreakPara')

    def char(self, pt=None, bold=None, color=None, face=None):
        ps = self.p.HCharShape
        self.a.GetDefault('CharShape', ps.HSet)
        if pt is not None:
            ps.Height = self.h.PointToHwpUnit(pt)
        if bold is not None:
            ps.Bold = 1 if bold else 0
        if color is not None:
            ps.TextColor = self.h.RGBColor(*color)
        if face is not None:
            for k in ('FaceNameHangul', 'FaceNameLatin', 'FaceNameHanja', 'FaceNameJapanese', 'FaceNameOther', 'FaceNameSymbol', 'FaceNameUser'):
                setattr(ps, k, face)
            for k in ('FontTypeHangul', 'FontTypeLatin', 'FontTypeHanja', 'FontTypeJapanese', 'FontTypeOther', 'FontTypeSymbol', 'FontTypeUser'):
                setattr(ps, k, 1)
        self.a.Execute('CharShape', ps.HSet)

    def align(self, how='center'):
        self.run({'center': 'ParagraphShapeAlignCenter', 'left': 'ParagraphShapeAlignLeft',
                  'right': 'ParagraphShapeAlignRight', 'justify': 'ParagraphShapeAlignJustify'}[how])

    def para_shape(self, left_mm=None, indent_mm=None, before_pt=None, after_pt=None, line_pct=None):
        ps = self.p.HParaShape
        self.a.GetDefault('ParagraphShape', ps.HSet)
        if left_mm is not None:
            ps.LeftMargin = self.mm(left_mm)
        if indent_mm is not None:
            ps.Indentation = self.mm(indent_mm)
        if before_pt is not None:
            ps.PrevSpacing = self.h.PointToHwpUnit(before_pt)
        if after_pt is not None:
            ps.NextSpacing = self.h.PointToHwpUnit(after_pt)
        if line_pct is not None:
            ps.LineSpacingType = 0
            ps.LineSpacing = line_pct
        self.a.Execute('ParagraphShape', ps.HSet)

    def cell_fill(self, rgb):
        ps = self.p.HCellBorderFill
        self.a.GetDefault('CellFill', ps.HSet)
        ps.FillAttr.type = self.h.BrushType('NullBrush|WinBrush')
        ps.FillAttr.WinBrushFaceColor = self.h.RGBColor(*rgb)
        ps.FillAttr.WinBrushHatchColor = self.h.RGBColor(0, 0, 0)
        ps.FillAttr.WinBrushFaceStyle = self.h.HatchStyle('None')
        ps.FillAttr.WindowsBrush = 1
        self.a.Execute('CellFill', ps.HSet)

    def table(self, rows, cols, widths_mm, row_h_mm=6.0, margin_mm=0.5, vmargin_mm=0.3):
        """widths_mm = 칸 바깥 폭(합 = 표 전체 폭). ColWidth 는 칸 안쪽 여백을 뺀 값으로 넣음(실측)."""
        ps = self.p.HTableCreation
        self.a.GetDefault('TableCreate', ps.HSet)
        ps.Rows = rows
        ps.Cols = cols
        ps.WidthType = 2
        ps.HeightType = 1
        inner = [w - 2 * margin_mm for w in widths_mm]
        tw = sum(inner)
        ps.WidthValue = self.mm(tw)
        ps.HeightValue = self.mm(row_h_mm * rows)
        ps.CreateItemArray('ColWidth', cols)
        for i, w in enumerate(inner):
            ps.ColWidth.SetItem(i, self.mm(w))
        ps.CreateItemArray('RowHeight', rows)
        for i in range(rows):
            ps.RowHeight.SetItem(i, self.mm(row_h_mm))
        ps.TableProperties.TreatAsChar = 1
        ps.TableProperties.Width = self.mm(tw)
        ps.TableProperties.CellMarginLeft = self.mm(margin_mm)
        ps.TableProperties.CellMarginRight = self.mm(margin_mm)
        ps.TableProperties.CellMarginTop = self.mm(vmargin_mm)
        ps.TableProperties.CellMarginBottom = self.mm(vmargin_mm)
        return self.a.Execute('TableCreate', ps.HSet)

    def picture(self, path, sizeoption=3, w_mm=0, h_mm=0):
        return self.h.InsertPicture(path, True, sizeoption, False, False, 0, int(w_mm), int(h_mm))

    def page_images(self, outdir, dpi=110):
        import os
        os.makedirs(outdir, exist_ok=True)
        n = self.h.PageCount
        for i in range(n):
            self.h.CreatePageImage(os.path.join(outdir, f'p{i+1:02d}.bmp'), i, dpi, 24, 'bmp')
        return n
