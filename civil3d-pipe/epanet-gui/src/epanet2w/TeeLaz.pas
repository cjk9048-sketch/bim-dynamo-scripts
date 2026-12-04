unit TeeLaz;

{-------------------------------------------------------------------}
{   Lazarus port helper unit (not part of the original EPANET2W).   }
{                                                                   }
{   A thin TeeChart-compatible layer on top of TAChart so that the  }
{   original chart code (written for Steema TeeChart) can be kept   }
{   almost unchanged:                                               }
{   - TChart: TAChart chart with the TeeChart members EPANET uses   }
{     (View3D, Chart3DPercent, BackWall, Series[] as TChartSeries,  }
{     Min/Max X/Y values, metafile export, zoom/scroll settings).   }
{   - TPointSeries, TFastLineSeries, TPieSeries.                    }
{   - Class helpers that add TeeChart property names to TAChart's   }
{     axis, legend, marks, pointer and series classes.              }
{   - Conversions between TeeChart enum ordinals (as stored in the  }
{     EPANET ini file) and TAChart enums.                           }
{   This unit must appear after the TAChart units in a uses clause. }
{-------------------------------------------------------------------}

{$mode delphi}

interface

uses
  Windows, Classes, SysUtils, Math, Graphics, Controls, Clipbrd,
  TAGraph, TAChartUtils, TATypes, TACustomSeries, TASeries, TASources,
  TAChartAxis, TAChartAxisUtils, TALegend, TATextElements, TATools,
  TADrawUtils,
  TACustomSource, LazMetafile;

const
  clTeeColor = clTAColor;

type
  // TeeChart legend styles
  TLegendStyle = (lsAuto, lsSeries, lsValues, lsLastValues);

  // TeeChart bar stacking styles
  TMultiBar = (mbNone, mbSide, mbStacked, mbStacked100);

  // TeeChart panning modes
  TPanningMode = (pmNone, pmHorizontal, pmVertical, pmBoth);

  TChart = class;

  { TeeChart's TChart.BackWall }
  TTeeGradient = class(TPersistent)
  private
    FVisible: Boolean;
    FStartColor: TColor;
    FEndColor: TColor;
  published
    property Visible: Boolean read FVisible write FVisible;
    property StartColor: TColor read FStartColor write FStartColor;
    property EndColor: TColor read FEndColor write FEndColor;
  end;

  TTeeWall = class(TPersistent)
  private
    FChart: TChart;
    FGradient: TTeeGradient;
    FTransparent: Boolean;
    FVisible: Boolean;
    function GetColor: TColor;
    procedure SetColor(Value: TColor);
    procedure SetTransparent(Value: Boolean);
    procedure SetVisible(Value: Boolean);
  public
    constructor Create(AChart: TChart);
    destructor Destroy; override;
    property Color: TColor read GetColor write SetColor;
    property Gradient: TTeeGradient read FGradient;
    property Transparent: Boolean read FTransparent write SetTransparent;
    property Visible: Boolean read FVisible write SetVisible;
  end;

  { TeeChart's TChart.Zoom }
  TTeeZoom = class(TPersistent)
  private
    FChart: TChart;
    FAllow: Boolean;
    FKeyShift: TShiftState;
    procedure SetAllow(Value: Boolean);
    procedure SetKeyShift(Value: TShiftState);
  public
    constructor Create(AChart: TChart);
    property Allow: Boolean read FAllow write SetAllow;
    property KeyShift: TShiftState read FKeyShift write SetKeyShift;
  end;

  { TeeChart-like chart }
  TChart = class(TAGraph.TChart)
  private
    FView3D: Boolean;
    FChart3DPercent: Integer;
    FBackWall: TTeeWall;
    FZoom: TTeeZoom;
    FScrollMouseButton: TMouseButton;
    FAutoRepaint: Boolean;
    FTools: TChartToolset;
    FZoomTool: TZoomDragTool;
    FPanTool: TPanDragTool;
    FAllowPanning: TPanningMode;
    FLeftValuesFormat: String;
    FBottomValuesFormat: String;
    FLegendPercent: Integer;
    FLegendHidden: Boolean;
    procedure TeeDrawLegend(ASender: TAGraph.TChart; ADrawer: IChartDrawer;
      AItems: TChartLegendItems; AItemSize: TPoint; const ARect: TRect;
      AColCount, ARowCount: Integer);
    function HasLegendItems: Boolean;
    procedure BeginTeeDraw;
    procedure EndTeeDraw;
    procedure SetAllowPanning(Value: TPanningMode);
    function GetLabelsAngle(Index: Integer): Integer;
    procedure SetLabelsAngle(Index: Integer; Value: Integer);
    procedure TeeBackWall(ASender: TAGraph.TChart; ADrawer: IChartDrawer;
      const ARect: TRect; var ADoDefaultDrawing: Boolean);
    procedure LeftMarkText(Sender: TObject; var AText: String; AMark: Double);
    procedure BottomMarkText(Sender: TObject; var AText: String; AMark: Double);
    function GetTeeSeries(Index: Integer): TChartSeries;
    procedure SetView3D(Value: Boolean);
    procedure SetChart3DPercent(Value: Integer);
    procedure SetAutoRepaint(Value: Boolean);
    procedure SetScrollMouseButton(Value: TMouseButton);
    function DataExtent(Axis: TChartAxis; WantMax: Boolean): Double;
  protected
    procedure Loaded; override;
    procedure Paint; override;
  public
    // TeeChart's axis LabelsAngle (TAChart keeps text angles in fonts)
    LabelsAngles: array[TChartAxisAlignment] of Integer;
    procedure NormalizeFonts;
    procedure TeeIntervals;
    procedure TeeAxisLook;
    // TeeChart's Legend.ColorWidth (percent); see TTeeLegendHelper
    property LegendPercent: Integer read FLegendPercent write FLegendPercent;
    constructor Create(AOwner: TComponent); override;
    destructor Destroy; override;
    procedure UpdateTools;
    procedure Apply3D;
    function MinXValue(Axis: TChartAxis): Double;
    function MaxXValue(Axis: TChartAxis): Double;
    function MinYValue(Axis: TChartAxis): Double;
    function MaxYValue(Axis: TChartAxis): Double;
    procedure DrawToMetafile(aMetafile: TMetafile);
    procedure SaveToMetafileEnh(const FileName: String);
    procedure CopyToClipBoardMetaFile(Enhanced: Boolean);
    procedure PrintPartialCanvas(ACanvas: TCanvas; const ARect: TRect);
    property Series[Index: Integer]: TChartSeries read GetTeeSeries;
    property View3D: Boolean read FView3D write SetView3D;
    property Chart3DPercent: Integer read FChart3DPercent write SetChart3DPercent;
    property BackWall: TTeeWall read FBackWall;
    property Zoom: TTeeZoom read FZoom;
    property ScrollMouseButton: TMouseButton read FScrollMouseButton
      write SetScrollMouseButton;
    property AutoRepaint: Boolean read FAutoRepaint write SetAutoRepaint;
  published
    property AllowPanning: TPanningMode read FAllowPanning write SetAllowPanning
      default pmBoth;
    // TeeChart's LeftAxis/BottomAxis.AxisValuesFormat (FormatFloat style)
    property LeftAxisValuesFormat: String read FLeftValuesFormat
      write FLeftValuesFormat;
    property BottomAxisValuesFormat: String read FBottomValuesFormat
      write FBottomValuesFormat;
    // TeeChart's LeftAxis/BottomAxis.LabelsAngle
    property LeftAxisLabelsAngle: Integer index Ord(calLeft)
      read GetLabelsAngle write SetLabelsAngle default 0;
    property BottomAxisLabelsAngle: Integer index Ord(calBottom)
      read GetLabelsAngle write SetLabelsAngle default 0;
  end;

  { TeeChart series classes. In TeeChart TLineSeries, TPointSeries and
    TFastLineSeries are siblings (none inherits from another), so they are
    declared as siblings here too and "is TLineSeries" tests behave as in
    the original code. }
  TLineSeries = class(TASeries.TLineSeries)
  end;

  TPointSeries = class(TASeries.TLineSeries)
  public
    constructor Create(AOwner: TComponent); override;
  end;

  TFastLineSeries = class(TASeries.TLineSeries)
  public
    constructor Create(AOwner: TComponent); override;
  end;

  { TeeChart series marks do not widen the axes (TAChart: AutoMargins) }
  TAreaSeries = class(TASeries.TAreaSeries)
  public
    constructor Create(AOwner: TComponent); override;
  end;

  TPieSeries = class(TASeries.TPieSeries)
  private
    FCircled: Boolean;
    FUsePatterns: Boolean;
    function GetRotationAngle: Integer;
    procedure SetRotationAngle(Value: Integer);
    function GetPiePen: TPen;
    function GetValueFormat: String;
    procedure SetValueFormat(const Value: String);
    procedure TeeMarkText(ASeries: TChartSeries; APointIndex, AXIndex,
      AYIndex: Integer; var AFormattedMark: String);
  protected
    procedure GetLegendItems(AItems: TChartLegendItems); override;
  public
    constructor Create(AOwner: TComponent); override;
    property Circled: Boolean read FCircled write FCircled;
    property UsePatterns: Boolean read FUsePatterns write FUsePatterns;
    property RotationAngle: Integer read GetRotationAngle write SetRotationAngle;
    property PiePen: TPen read GetPiePen;
    property ValueFormat: String read GetValueFormat write SetValueFormat;
  end;

  { TeeChart's pie legend symbol: a small framed square }
  TTeeLegendSquare = class(TLegendItem)
  public
    procedure Draw(ADrawer: IChartDrawer; const ARect: TRect); override;
  end;

  { Axis tick source used to honour TeeChart's fixed axis Increment }
  TTeeTickSource = class(TListChartSource)
  public
    Increment: Double;
  end;

  { TeeChart names for TAChart axis members }
  TTeeAxisHelper = class helper for TChartAxis
  private
    function GetTickSource: TTeeTickSource;
    procedure RebuildTicks;
    function GetMinimum: Double;
    function GetMaximum: Double;
    function GetIncrement: Double;
    procedure SetMinimum(Value: Double);
    procedure SetMaximum(Value: Double);
    procedure SetIncrement(Value: Double);
    function GetAutomatic: Boolean;
    procedure SetAutomatic(Value: Boolean);
    function GetAutomaticMinimum: Boolean;
    procedure SetAutomaticMinimum(Value: Boolean);
    function GetAutomaticMaximum: Boolean;
    procedure SetAutomaticMaximum(Value: Boolean);
    function GetLabelsFont: TFont;
    function GetHorizontal: Boolean;
    function GetRound: Boolean;
    procedure SetRound(Value: Boolean);
    function GetLabelsAngle: Integer;
    procedure SetLabelsAngle(Value: Integer);
  public
    procedure SetMinMax(AMin, AMax: Double);
    function IsDateTime: Boolean;
    property Minimum: Double read GetMinimum write SetMinimum;
    property Maximum: Double read GetMaximum write SetMaximum;
    property Increment: Double read GetIncrement write SetIncrement;
    property Automatic: Boolean read GetAutomatic write SetAutomatic;
    property AutomaticMinimum: Boolean read GetAutomaticMinimum
      write SetAutomaticMinimum;
    property AutomaticMaximum: Boolean read GetAutomaticMaximum
      write SetAutomaticMaximum;
    property LabelsFont: TFont read GetLabelsFont;
    property Horizontal: Boolean read GetHorizontal;
    property MaximumRound: Boolean read GetRound write SetRound;
    property MinimumRound: Boolean read GetRound write SetRound;
    property LabelsAngle: Integer read GetLabelsAngle write SetLabelsAngle;
  end;

  { TeeChart's axis/chart title font name (TAChart: LabelFont) }
  TTeeAxisTitleHelper = class helper for TChartAxisTitle
  private
    function GetFont: TFont;
  public
    property Font: TFont read GetFont;
  end;

  { TeeChart names for TAChart legend members }
  TTeeLegendHelper = class helper for TChartLegend
  private
    function GetColorWidth: Integer;
    procedure SetColorWidth(Value: Integer);
    function GetColor: TColor;
    procedure SetColor(Value: TColor);
    function GetTransparent: Boolean;
    procedure SetTransparent(Value: Boolean);
    function GetTeeAlignment: Integer;
    procedure SetTeeAlignment(Value: Integer);
  public
    property ColorWidth: Integer read GetColorWidth write SetColorWidth;
    property Color: TColor read GetColor write SetColor;
    property Transparent: Boolean read GetTransparent write SetTransparent;
    // TeeChart TLegendAlignment ordinal: 0=Left 1=Right 2=Top 3=Bottom
    property TeeAlignment: Integer read GetTeeAlignment write SetTeeAlignment;
  end;

  { TeeChart names for TAChart series marks }
  TTeeMarksHelper = class helper for TChartMarks
  private
    function GetTransparent: Boolean;
    procedure SetTransparent(Value: Boolean);
    function GetBackColor: TColor;
    procedure SetBackColor(Value: TColor);
    function GetArrow: TChartLinkPen;
    function GetClip: Boolean;
    procedure SetClip(Value: Boolean);
    function GetTeeStyle: Integer;
    procedure SetTeeStyle(Value: Integer);
  public
    property Transparent: Boolean read GetTransparent write SetTransparent;
    property BackColor: TColor read GetBackColor write SetBackColor;
    property Arrow: TChartLinkPen read GetArrow;
    property Clip: Boolean read GetClip write SetClip;
    // TeeChart TSeriesMarksStyle ordinal (smsValue = 0 ...)
    property TeeStyle: Integer read GetTeeStyle write SetTeeStyle;
  end;

  { TeeChart names for TAChart series pointer }
  TTeePointerHelper = class helper for TSeriesPointer
  private
    function GetColor: TColor;
    procedure SetColor(Value: TColor);
    function GetSize: Integer;
    procedure SetSize(Value: Integer);
    function GetTeeStyle: Integer;
    procedure SetTeeStyle(Value: Integer);
  public
    property Color: TColor read GetColor write SetColor;
    property Size: Integer read GetSize write SetSize;
    // TeeChart TSeriesPointerStyle ordinal (psRectangle = 0 ...)
    property TeeStyle: Integer read GetTeeStyle write SetTeeStyle;
  end;

{ Enum conversions (TeeChart ordinals <-> TAChart) }
function TeePenStyle(Index: Integer): TPenStyle;

{ TeeChart's TBarSeries.MultiBar (mbNone / mbSide). TAChart has no stacking
  of separate series, so mbStacked/mbStacked100 are drawn like mbNone. }
function BarMultiBar(S: TBarSeries): Integer;
procedure SetBarMultiBar(C: TAGraph.TChart; Value: Integer);

implementation

const
  // TeeChart TSeriesPointerStyle order:
  // psRectangle, psCircle, psTriangle, psDownTriangle, psCross,
  // psDiagCross, psStar, psDiamond, psSmallDot
  TeePointerStyles: array[0..8] of TSeriesPointerStyle = (
    psRectangle, psCircle, psTriangle, psDownTriangle, psCross,
    psDiagCross, psStar, psDiamond, psPoint);

function TeePenStyle(Index: Integer): TPenStyle;
begin
  // TeeChart/VCL pen styles: psSolid, psDash, psDot, psDashDot, psDashDotDot
  if (Index >= Ord(Low(TPenStyle))) and (Index <= Ord(High(TPenStyle))) then
    Result := TPenStyle(Index)
  else
    Result := psSolid;
end;

function BarMultiBar(S: TBarSeries): Integer;
begin
  if S.BarOffsetPercent <> 0 then Result := Ord(mbSide)
  else Result := Ord(mbNone);
end;

procedure SetBarMultiBar(C: TAGraph.TChart; Value: Integer);
var
  I, N, K, W: Integer;
begin
  N := 0;
  for I := 0 to C.SeriesCount - 1 do
    if C.Series[I] is TBarSeries then Inc(N);
  K := 0;
  for I := 0 to C.SeriesCount - 1 do
    if C.Series[I] is TBarSeries then
      with TBarSeries(C.Series[I]) do
      begin
        if (Value = Ord(mbSide)) and (N > 1) then
        begin
          W := 70 div N;
          BarWidthPercent := W;
          BarOffsetPercent := Round((K - (N - 1) / 2) * W);
        end
        else
        begin
          BarWidthPercent := 70;
          BarOffsetPercent := 0;
        end;
        Inc(K);
      end;
end;

{ TTeeWall }

constructor TTeeWall.Create(AChart: TChart);
begin
  inherited Create;
  FChart := AChart;
  FGradient := TTeeGradient.Create;
  FVisible := True;
end;

destructor TTeeWall.Destroy;
begin
  FGradient.Free;
  inherited Destroy;
end;

function TTeeWall.GetColor: TColor;
begin
  Result := FChart.BackColor;
end;

procedure TTeeWall.SetColor(Value: TColor);
begin
  FChart.BackColor := Value;
end;

procedure TTeeWall.SetTransparent(Value: Boolean);
begin
  FTransparent := Value;
end;

procedure TTeeWall.SetVisible(Value: Boolean);
begin
  FVisible := Value;
end;

{ TTeeZoom }

constructor TTeeZoom.Create(AChart: TChart);
begin
  inherited Create;
  FChart := AChart;
  FAllow := True;
end;

procedure TTeeZoom.SetAllow(Value: Boolean);
begin
  FAllow := Value;
  FChart.UpdateTools;
end;

procedure TTeeZoom.SetKeyShift(Value: TShiftState);
begin
  FKeyShift := Value;
  FChart.UpdateTools;
end;

{ TChart }

constructor TChart.Create(AOwner: TComponent);
begin
  inherited Create(AOwner);
  FBackWall := TTeeWall.Create(Self);
  FZoom := TTeeZoom.Create(Self);
  FChart3DPercent := 15;
  FAllowPanning := pmBoth;
  FLeftValuesFormat := '#,##0.###';     // TeeChart default
  FBottomValuesFormat := '#,##0.###';
  LeftAxis.OnGetMarkText := LeftMarkText;
  BottomAxis.OnGetMarkText := BottomMarkText;
  OnBeforeCustomDrawBackWall := TeeBackWall;
  OnDrawLegend := TeeDrawLegend;
  Legend.Spacing := 3;
  Legend.MarginY := 5;
  TeeIntervals;
  TeeAxisLook;
  // TeeChart default title / foot colours
  Title.Font.Color := clBlue;
  Foot.Font.Color := clRed;
  FAutoRepaint := True;
  FScrollMouseButton := mbRight;
  // TeeChart puts the axis minimum/maximum right at the plot frame.
  // (1 pixel, not 0: TAChart drops labels lying exactly on the frame.)
  Margins.Left := 1;
  Margins.Right := 1;
  Margins.Top := 1;
  Margins.Bottom := 1;
  BackColor := clWhite;
  Frame.Visible := True;
  // Axis titles are shown in TeeChart whenever a caption is set
  LeftAxis.Title.Visible := True;
  BottomAxis.Title.Visible := True;
  LeftAxis.Grid.Style := psSolid;
  BottomAxis.Grid.Style := psSolid;
  LeftAxis.Grid.Color := clSilver;
  BottomAxis.Grid.Color := clSilver;
  // TeeChart default: left-drag zooms, right-drag scrolls
  FTools := TChartToolset.Create(Self);
  FZoomTool := TZoomDragTool.Create(FTools);
  FZoomTool.Toolset := FTools;
  FZoomTool.Shift := [ssLeft];
  FZoomTool.RestoreExtentOn := [zreDragTopLeft, zreDragTopRight,
    zreDragBottomLeft, zreClick];
  FPanTool := TPanDragTool.Create(FTools);
  FPanTool.Toolset := FTools;
  FPanTool.Shift := [ssRight];
  Toolset := FTools;
  UpdateTools;
end;

destructor TChart.Destroy;
begin
  Toolset := nil;
  FBackWall.Free;
  FZoom.Free;
  inherited Destroy;
end;

procedure TChart.Loaded;
begin
  inherited Loaded;
  // the axis list may have been re-created from the form file
  LeftAxis.OnGetMarkText := LeftMarkText;
  BottomAxis.OnGetMarkText := BottomMarkText;
  TeeIntervals;
  TeeAxisLook;
  // a legend above or below the chart lists its items in one row
  if Legend.Alignment in [laTopCenter, laBottomCenter] then
    Legend.ColumnCount := 99;
  // AllowZoom read from the form file is TeeChart's Zoom.Allow;
  // zooming itself is done by the zoom tool.
  FZoom.FAllow := AllowZoom;
  AllowZoom := False;
  UpdateTools;
end;

procedure TChart.TeeBackWall(ASender: TAGraph.TChart; ADrawer: IChartDrawer;
  const ARect: TRect; var ADoDefaultDrawing: Boolean);
// TeeChart draws no back wall (and no frame) behind a pie chart
var
  I: Integer;
begin
  for I := 0 to SeriesCount - 1 do
    if (inherited Series[I] is TASeries.TPieSeries) and
       inherited Series[I].Active then
    begin
      ADoDefaultDrawing := False;
      Exit;
    end;
end;

procedure TChart.LeftMarkText(Sender: TObject; var AText: String; AMark: Double);
begin
  if (LeftAxis.Marks.Style = smsValue) and (FLeftValuesFormat <> '') then
    AText := FormatFloat(FLeftValuesFormat, AMark);
end;

procedure TChart.BottomMarkText(Sender: TObject; var AText: String; AMark: Double);
begin
  if (BottomAxis.Marks.Style = smsValue) and (FBottomValuesFormat <> '') then
    AText := FormatFloat(FBottomValuesFormat, AMark);
end;

function TChart.GetLabelsAngle(Index: Integer): Integer;
begin
  Result := LabelsAngles[TChartAxisAlignment(Index)];
end;

procedure TChart.SetLabelsAngle(Index: Integer; Value: Integer);
begin
  LabelsAngles[TChartAxisAlignment(Index)] := Value;
end;

procedure TChart.NormalizeFonts;
// TeeChart draws a vertical axis title turned 90 degrees and the axis
// labels at their LabelsAngle, whatever font is assigned to them. In
// TAChart the angle is part of the font, so the original code's
// "LabelsFont.Assign(Title.Font)" etc. would carry angles across.
var
  I, O: Integer;
  A: TChartAxis;
begin
  for I := 0 to AxisList.Count - 1 do
  begin
    A := AxisList[I];
    if A.IsVertical then O := 900 else O := 0;
    if A.Title.LabelFont.Orientation <> O then
      A.Title.LabelFont.Orientation := O;
    O := LabelsAngles[A.Alignment] * 10;
    if A.Marks.LabelFont.Orientation <> O then
      A.Marks.LabelFont.Orientation := O;
  end;
end;

procedure TChart.TeeIntervals;
// TeeChart picks the smallest 1-2-5 label step whose spacing exceeds the
// label size (about a text line on a vertical axis, a few numbers' width
// on a horizontal one). TAChart picks a step whose spacing lies within
// [MinLength, MaxLength] pixels; with MaxLength = 2.5 x MinLength that is
// the same smallest fitting step.
var
  I: Integer;
begin
  for I := 0 to AxisList.Count - 1 do
    with AxisList[I].Intervals do
      if AxisList[I].IsVertical then
      begin
        MinLength := 13;
        MaxLength := 32;
      end
      else
      begin
        MinLength := 45;
        MaxLength := 112;
      end;
end;

procedure TChart.TeeAxisLook;
// TeeChart axis defaults as measured on the original program's graphs:
// grey ticks reaching 4-5 pixels out of the (2 pixel) axis line, and the
// vertical axis title set further off its labels than TAChart does.
var
  I: Integer;
begin
  for I := 0 to AxisList.Count - 1 do
    with AxisList[I] do
    begin
      TickColor := clGray;
      if IsVertical then
      begin
        TickLength := 6;
        Title.Distance := 12;
      end
      else
      begin
        TickLength := 5;
      end;
    end;
end;

function TChart.HasLegendItems: Boolean;
var
  I: Integer;
  S: TBasicChartSeries;
begin
  for I := 0 to SeriesCount - 1 do
  begin
    S := inherited Series[I];
    if S.Active and (S is TCustomChartSeries) and
       TCustomChartSeries(S).Legend.Visible then Exit(True);
  end;
  Result := False;
end;

procedure TChart.BeginTeeDraw;
// Settings that TeeChart works out when it draws:
// - Legend.ColorWidth is a percentage (60 % gives a 12 pixel line symbol;
//   a pie legend's square symbol takes 24 % = 16 pixels with its gap)
// - a legend with nothing to list is not drawn and takes no room
var
  I: Integer;
  Pie: Boolean;
begin
  NormalizeFonts;
  DisableRedrawing;
  try
    if FLegendPercent > 0 then
    begin
      Pie := False;
      for I := 0 to SeriesCount - 1 do
        if (inherited Series[I] is TASeries.TPieSeries) and
           inherited Series[I].Active then Pie := True;
      if Pie then
        Legend.SymbolWidth := Max(1, Round(FLegendPercent * 2 / 3))
      else
        Legend.SymbolWidth := Max(1, Round(FLegendPercent / 5));
    end;
    FLegendHidden := Legend.Visible and not HasLegendItems;
    if FLegendHidden then Legend.Visible := False;
  finally
    EnableRedrawing;
  end;
end;

procedure TChart.EndTeeDraw;
begin
  if not FLegendHidden then Exit;
  DisableRedrawing;
  try
    Legend.Visible := True;
  finally
    EnableRedrawing;
  end;
  FLegendHidden := False;
end;

procedure TChart.TeeDrawLegend(ASender: TAGraph.TChart; ADrawer: IChartDrawer;
  AItems: TChartLegendItems; AItemSize: TPoint; const ARect: TRect;
  AColCount, ARowCount: Integer);
// TeeChart's legend has a soft shadow below and to the right (measured:
// 3 rows below darkening the panel by 75/50/30 %, 1 column right by 57 %)
const
  Shade: array[0..2] of Double = (0.75, 0.5, 0.3);
var
  D: TChartLegendDrawingData;
  Bg: TColor;
  K, W, X, Pitch: Integer;
  R: TRect;
  PrevFont: TFont;

  function Darker(A: Double): TColor;
  begin
    Result := RGBToColor(Round(Red(Bg) * (1 - A)), Round(Green(Bg) * (1 - A)),
      Round(Blue(Bg) * (1 - A)));
  end;

begin
  R := ARect;
  // A one-row legend (top/bottom) is laid out as TeeChart does (measured):
  // 7 px before the first symbol, the text 6 px after the symbol and 10 px
  // after the text, 11 px after the last text. TAChart puts the same
  // spacing (Legend.Spacing) around everything, so it is drawn here.
  Pitch := AItemSize.X + 12;
  // a pie legend (squares) is packed closer (measured: 68 px a slice)
  if (AItems.Count > 0) and (AItems[0] is TTeeLegendSquare) then
    Pitch := AItemSize.X + 4;
  if (ARowCount = 1) and (AItems.Count > 0) and
     (Legend.Alignment in [laTopCenter, laBottomCenter]) then
  begin
    // TeeChart also keeps the legend 3 px nearer the title than the room
    // it leaves under it (Legend.MarginY = 5 sets that room)
    W := AItems.Count * Pitch + 8;
    X := (ARect.Left + ARect.Right - W) div 2;
    R := Rect(X, ARect.Top - 3, X + W, ARect.Bottom - 3);
  end;
  if Legend.BackgroundBrush.Style <> bsClear then
  begin
    Bg := ColorToRGB(Color);
    ADrawer.SetPenParams(psClear, clBlack);
    for K := 0 to 2 do
    begin
      ADrawer.SetBrushParams(bsSolid, Darker(Shade[K]));
      ADrawer.FillRect(R.Left + 3, R.Bottom + K, R.Right + 1, R.Bottom + K + 1);
    end;
    ADrawer.SetBrushParams(bsSolid, Darker(0.57));
    ADrawer.FillRect(R.Right, R.Top + 4, R.Right + 1, R.Bottom);
  end;
  if R.Left <> ARect.Left then
  begin
    ADrawer.Brush := Legend.BackgroundBrush;
    if Legend.Frame.Visible then
      ADrawer.Pen := Legend.Frame
    else
      ADrawer.SetPenParams(psClear, clBlack);
    ADrawer.Rectangle(R);
    PrevFont := nil;
    for K := 0 to AItems.Count - 1 do
    begin
      AItems[K].TextFormat := Legend.TextFormat;
      AItems[K].UpdateFont(ADrawer, PrevFont);
      ADrawer.Brush := Legend.BackgroundBrush;
      if Legend.SymbolFrame.Visible then
        ADrawer.Pen := Legend.SymbolFrame
      else
        ADrawer.SetPenParams(psClear, clBlack);
      AItems[K].Draw(ADrawer, Bounds(R.Left + 7 + K * Pitch,
        R.Top + Legend.Spacing, Legend.SymbolWidth, AItemSize.Y));
    end;
    Exit;
  end;
  D.FBounds := ARect;
  D.FColCount := AColCount;
  D.FDrawer := ADrawer;
  D.FItems := AItems;
  D.FItemSize := AItemSize;
  D.FRowCount := ARowCount;
  Legend.Draw(D);
end;

procedure TChart.Paint;
begin
  BeginTeeDraw;
  try
    inherited Paint;
  finally
    EndTeeDraw;
  end;
end;

procedure TChart.SetAllowPanning(Value: TPanningMode);
begin
  FAllowPanning := Value;
  UpdateTools;
end;

procedure TChart.UpdateTools;
begin
  if FZoomTool = nil then Exit;
  AllowZoom := False;
  FZoomTool.Enabled := FZoom.Allow;
  FZoomTool.Shift := FZoom.KeyShift + [ssLeft];
  case FScrollMouseButton of
    mbLeft:   FPanTool.Shift := [ssLeft];
    mbMiddle: FPanTool.Shift := [ssMiddle];
    else      FPanTool.Shift := [ssRight];
  end;
  // A plain left-drag pans when the zoom needs a shift key (as TeeChart)
  FPanTool.Enabled := (FAllowPanning <> pmNone) and
    not ((FPanTool.Shift = FZoomTool.Shift) and FZoom.Allow);
  case FAllowPanning of
    pmHorizontal: FPanTool.LimitToExtent := [pdUp, pdDown];
    pmVertical:   FPanTool.LimitToExtent := [pdLeft, pdRight];
    else          FPanTool.LimitToExtent := [];
  end;
end;

procedure TChart.SetScrollMouseButton(Value: TMouseButton);
begin
  FScrollMouseButton := Value;
  UpdateTools;
end;

function TChart.GetTeeSeries(Index: Integer): TChartSeries;
begin
  Result := inherited Series[Index] as TChartSeries;
end;

procedure TChart.Apply3D;
var
  I, D: Integer;
begin
  if FView3D then
    D := Max(1, Round(FChart3DPercent * Min(Width, Height) / 400))
  else
    D := 0;
  Depth := D;
  for I := 0 to SeriesCount - 1 do
    if inherited Series[I] is TBasicPointSeries then
      TBasicPointSeries(inherited Series[I]).Depth := D
    else if inherited Series[I] is TASeries.TPieSeries then
      TASeries.TPieSeries(inherited Series[I]).Depth := D;
end;

procedure TChart.SetView3D(Value: Boolean);
begin
  FView3D := Value;
  Apply3D;
end;

procedure TChart.SetChart3DPercent(Value: Integer);
begin
  FChart3DPercent := Value;
  Apply3D;
end;

procedure TChart.SetAutoRepaint(Value: Boolean);
begin
  FAutoRepaint := Value;
  if Value then Invalidate;
end;

function TChart.DataExtent(Axis: TChartAxis; WantMax: Boolean): Double;
var
  I: Integer;
  S: TChartSeries;
  E: TDoubleRect;
  First: Boolean;
  V: Double;
begin
  Result := 0;
  First := True;
  for I := 0 to SeriesCount - 1 do
  begin
    if not (inherited Series[I] is TChartSeries) then Continue;
    S := TChartSeries(inherited Series[I]);
    if not S.Active or (S.Count = 0) then Continue;
    E := S.Extent;
    if Axis.IsVertical then
    begin
      if WantMax then V := E.b.Y else V := E.a.Y;
    end
    else
    begin
      if WantMax then V := E.b.X else V := E.a.X;
    end;
    if IsNan(V) or IsInfinite(V) then Continue;
    if First then Result := V
    else if WantMax then Result := Max(Result, V)
    else Result := Min(Result, V);
    First := False;
  end;
end;

function TChart.MinXValue(Axis: TChartAxis): Double;
begin
  Result := DataExtent(Axis, False);
end;

function TChart.MaxXValue(Axis: TChartAxis): Double;
begin
  Result := DataExtent(Axis, True);
end;

function TChart.MinYValue(Axis: TChartAxis): Double;
begin
  Result := DataExtent(Axis, False);
end;

function TChart.MaxYValue(Axis: TChartAxis): Double;
begin
  Result := DataExtent(Axis, True);
end;

procedure TChart.DrawToMetafile(aMetafile: TMetafile);
var
  C: TMetafileCanvas;
begin
  aMetafile.Width := Width;
  aMetafile.Height := Height;
  C := TMetafileCanvas.Create(aMetafile, 0);
  try
    BeginTeeDraw;
    try
      PaintOnCanvas(C, Rect(0, 0, Width, Height));
    finally
      EndTeeDraw;
    end;
  finally
    C.Free;
  end;
end;

procedure TChart.SaveToMetafileEnh(const FileName: String);
var
  MF: TMetafile;
begin
  MF := TMetafile.Create;
  try
    DrawToMetafile(MF);
    MF.SaveToFile(FileName);
  finally
    MF.Free;
  end;
end;

procedure TChart.CopyToClipBoardMetaFile(Enhanced: Boolean);
var
  MF: TMetafile;
begin
  MF := TMetafile.Create;
  try
    DrawToMetafile(MF);
    MF.Enhanced := Enhanced;
    MF.CopyToClipboard;
  finally
    MF.Free;
  end;
end;

procedure TChart.PrintPartialCanvas(ACanvas: TCanvas; const ARect: TRect);
begin
  BeginTeeDraw;
  try
    PaintOnCanvas(ACanvas, ARect);
  finally
    EndTeeDraw;
  end;
end;

{ TPointSeries }

constructor TPointSeries.Create(AOwner: TComponent);
begin
  inherited Create(AOwner);
  LineType := ltNone;
  ShowPoints := True;
  Pointer.Style := psRectangle;
end;

{ TFastLineSeries }

constructor TFastLineSeries.Create(AOwner: TComponent);
begin
  inherited Create(AOwner);
  ShowPoints := False;
end;

{ TAreaSeries }

constructor TAreaSeries.Create(AOwner: TComponent);
begin
  inherited Create(AOwner);
  Marks.AutoMargins := False;
  // TeeChart marks (measured): the box sits right on the point, above it
  // even for zero values, with roomier padding and rounded corners
  Marks.Distance := 0;
  MarkPositions := lmpPositive;
  Marks.Shape := clsRoundRect;
  Marks.Margins.Left := 8;
  Marks.Margins.Right := 9;
  Marks.Margins.Bottom := 3;
end;

{ TPieSeries }

constructor TPieSeries.Create(AOwner: TComponent);
begin
  inherited Create(AOwner);
  FCircled := True;
  // TeeChart's pie legend (lsValues) lists each slice as "value label"
  Legend.Multiplicity := lmPoint;
  Legend.Format := '%0:.1f %2:s';
  OnGetMarkText := TeeMarkText;
end;

procedure TPieSeries.TeeMarkText(ASeries: TChartSeries; APointIndex, AXIndex,
  AYIndex: Integer; var AFormattedMark: String);
// TeeChart writes a percentage with a space before the sign ("38.99 %")
var
  N: Integer;
begin
  N := Length(AFormattedMark);
  if (N > 1) and (AFormattedMark[N] = '%') and (AFormattedMark[N - 1] <> ' ') then
    Insert(' ', AFormattedMark, N);
end;

procedure TPieSeries.GetLegendItems(AItems: TChartLegendItems);
// TeeChart lists pie slices with a small square, not a slice shape
var
  I: Integer;
begin
  if Legend.Multiplicity <> lmPoint then
  begin
    inherited GetLegendItems(AItems);
    Exit;
  end;
  for I := 0 to Count - 1 do
    AItems.Add(TTeeLegendSquare.Create(LegendTextPoint(I), SliceColor(I)));
end;

{ TTeeLegendSquare }

procedure TTeeLegendSquare.Draw(ADrawer: IChartDrawer; const ARect: TRect);
// measured on the original: a 9 pixel square with a dark frame
var
  Y: Integer;
begin
  Y := (ARect.Top + ARect.Bottom) div 2 - 4;
  ADrawer.SetPenParams(psSolid, clBlack);
  ADrawer.SetBrushParams(bsSolid, ColorToRGB(Color));
  ADrawer.Rectangle(ARect.Left, Y, ARect.Left + 9, Y + 9);
  inherited Draw(ADrawer, ARect);
end;

function TPieSeries.GetRotationAngle: Integer;
begin
  Result := Round(StartAngle);
end;

procedure TPieSeries.SetRotationAngle(Value: Integer);
begin
  StartAngle := Value;
end;

function TPieSeries.GetPiePen: TPen;
begin
  Result := EdgePen;
end;

function TPieSeries.GetValueFormat: String;
begin
  Result := Marks.Format;
end;

procedure TPieSeries.SetValueFormat(const Value: String);
begin
  { TeeChart ValueFormat (e.g. '0.0') only affects how values are shown;
    TAChart marks use Format() strings, so keep TAChart's default. }
end;

{ TTeeAxisHelper }

function TTeeAxisHelper.GetTickSource: TTeeTickSource;
begin
  if Marks.Source is TTeeTickSource then
    Result := TTeeTickSource(Marks.Source)
  else
    Result := nil;
end;

procedure TTeeAxisHelper.RebuildTicks;
var
  Src: TTeeTickSource;
  V, Lo, Hi, Step: Double;
  N: Integer;
begin
  Src := GetTickSource;
  if Src = nil then Exit;
  Step := Src.Increment;
  Src.BeginUpdate;
  try
    Src.Clear;
    if Range.UseMin and Range.UseMax and (Step > 0) then
    begin
      Lo := Range.Min;
      Hi := Range.Max;
      N := 0;
      V := Lo;
      while (V <= Hi + Step * 1.0e-6) and (N < 1000) do
      begin
        Src.Add(V, V);
        Inc(N);
        V := Lo + N * Step;
      end;
    end;
  finally
    Src.EndUpdate;
  end;
  if Src.Count = 0 then
  begin
    Marks.Source := nil;
    Src.Free;
  end;
end;

function TTeeAxisHelper.GetMinimum: Double;
var
  C: TCustomChart;
begin
  if Range.UseMin then Exit(Range.Min);
  C := GetChart;
  if not (C is TAGraph.TChart) then Exit(0);
  if IsVertical then Result := TAGraph.TChart(C).CurrentExtent.a.Y
  else Result := TAGraph.TChart(C).CurrentExtent.a.X;
end;

function TTeeAxisHelper.GetMaximum: Double;
var
  C: TCustomChart;
begin
  if Range.UseMax then Exit(Range.Max);
  C := GetChart;
  if not (C is TAGraph.TChart) then Exit(0);
  if IsVertical then Result := TAGraph.TChart(C).CurrentExtent.b.Y
  else Result := TAGraph.TChart(C).CurrentExtent.b.X;
end;

function TTeeAxisHelper.GetIncrement: Double;
var
  Src: TTeeTickSource;
begin
  Src := GetTickSource;
  if Src = nil then Result := 0 else Result := Src.Increment;
end;

procedure TTeeAxisHelper.SetMinimum(Value: Double);
begin
  Range.Min := Value;
  RebuildTicks;
end;

procedure TTeeAxisHelper.SetMaximum(Value: Double);
begin
  Range.Max := Value;
  RebuildTicks;
end;

procedure TTeeAxisHelper.SetIncrement(Value: Double);
var
  Src: TTeeTickSource;
begin
  Src := GetTickSource;
  if Value <= 0 then
  begin
    if Src <> nil then
    begin
      Marks.Source := nil;
      Src.Free;
    end;
    Exit;
  end;
  if Src = nil then
  begin
    Src := TTeeTickSource.Create(GetChart);
    Marks.Source := Src;
    Marks.Style := smsValue;
  end;
  Src.Increment := Value;
  RebuildTicks;
end;

function TTeeAxisHelper.GetAutomatic: Boolean;
begin
  Result := not (Range.UseMin or Range.UseMax);
end;

procedure TTeeAxisHelper.SetAutomatic(Value: Boolean);
begin
  if Value then
  begin
    Range.UseMin := False;
    Range.UseMax := False;
    SetIncrement(0);
  end;
end;

function TTeeAxisHelper.GetAutomaticMinimum: Boolean;
begin
  Result := not Range.UseMin;
end;

procedure TTeeAxisHelper.SetAutomaticMinimum(Value: Boolean);
begin
  Range.UseMin := not Value;
  RebuildTicks;
end;

function TTeeAxisHelper.GetAutomaticMaximum: Boolean;
begin
  Result := not Range.UseMax;
end;

procedure TTeeAxisHelper.SetAutomaticMaximum(Value: Boolean);
begin
  Range.UseMax := not Value;
  RebuildTicks;
end;

procedure TTeeAxisHelper.SetMinMax(AMin, AMax: Double);
begin
  Range.Min := AMin;
  Range.Max := AMax;
  Range.UseMin := True;
  Range.UseMax := True;
  RebuildTicks;
end;

function TTeeAxisHelper.IsDateTime: Boolean;
begin
  Result := False;
end;

function TTeeAxisHelper.GetLabelsFont: TFont;
begin
  Result := Marks.LabelFont;
end;

function TTeeAxisHelper.GetHorizontal: Boolean;
begin
  Result := not IsVertical;
end;

function TTeeAxisHelper.GetRound: Boolean;
begin
  Result := False;
end;

procedure TTeeAxisHelper.SetRound(Value: Boolean);
begin
  { TAChart picks round tick values itself }
end;

function TTeeAxisHelper.GetLabelsAngle: Integer;
begin
  if GetChart is TChart then
    Result := TChart(GetChart).LabelsAngles[Alignment]
  else
    Result := Marks.LabelFont.Orientation div 10;
end;

procedure TTeeAxisHelper.SetLabelsAngle(Value: Integer);
begin
  if GetChart is TChart then
    TChart(GetChart).LabelsAngles[Alignment] := Value;
  Marks.LabelFont.Orientation := Value * 10;
end;

{ TTeeAxisTitleHelper }

function TTeeAxisTitleHelper.GetFont: TFont;
begin
  Result := LabelFont;
end;

{ TTeeLegendHelper }

function TTeeLegendHelper.GetColorWidth: Integer;
begin
  if (GetOwner is TChart) and (TChart(GetOwner).LegendPercent > 0) then
    Result := TChart(GetOwner).LegendPercent
  else
    Result := SymbolWidth;
end;

procedure TTeeLegendHelper.SetColorWidth(Value: Integer);
// TeeChart's ColorWidth is a percentage; the pixel width is set when the
// chart is drawn (TChart.BeginTeeDraw)
begin
  if Value <= 0 then Exit;
  if GetOwner is TChart then
  begin
    TChart(GetOwner).LegendPercent := Value;
    TChart(GetOwner).Invalidate;
  end
  else
    SymbolWidth := Value;
end;

function TTeeLegendHelper.GetColor: TColor;
begin
  Result := BackgroundBrush.Color;
end;

procedure TTeeLegendHelper.SetColor(Value: TColor);
begin
  BackgroundBrush.Color := Value;
end;

function TTeeLegendHelper.GetTransparent: Boolean;
begin
  Result := BackgroundBrush.Style = bsClear;
end;

procedure TTeeLegendHelper.SetTransparent(Value: Boolean);
begin
  if Value then BackgroundBrush.Style := bsClear
  else BackgroundBrush.Style := bsSolid;
end;

function TTeeLegendHelper.GetTeeAlignment: Integer;
begin
  case Alignment of
    laTopLeft, laCenterLeft, laBottomLeft: Result := 0;
    laTopRight, laCenterRight, laBottomRight: Result := 1;
    laTopCenter: Result := 2;
    else Result := 3;
  end;
end;

procedure TTeeLegendHelper.SetTeeAlignment(Value: Integer);
begin
  case Value of
    0: Alignment := laTopLeft;
    1: Alignment := laTopRight;
    2: Alignment := laTopCenter;
    else Alignment := laBottomCenter;
  end;
  // TeeChart lists the items of a top/bottom legend in one row
  if Value >= 2 then ColumnCount := 99 else ColumnCount := 1;
end;

{ TTeeMarksHelper }

function TTeeMarksHelper.GetTransparent: Boolean;
begin
  Result := LabelBrush.Style = bsClear;
end;

procedure TTeeMarksHelper.SetTransparent(Value: Boolean);
begin
  if Value then
  begin
    LabelBrush.Style := bsClear;
    Frame.Visible := False;
  end
  else
  begin
    LabelBrush.Style := bsSolid;
    Frame.Visible := True;
  end;
end;

function TTeeMarksHelper.GetBackColor: TColor;
begin
  Result := LabelBrush.Color;
end;

procedure TTeeMarksHelper.SetBackColor(Value: TColor);
begin
  LabelBrush.Color := Value;
end;

function TTeeMarksHelper.GetArrow: TChartLinkPen;
begin
  Result := LinkPen;
end;

function TTeeMarksHelper.GetClip: Boolean;
begin
  Result := Clipped;
end;

procedure TTeeMarksHelper.SetClip(Value: Boolean);
begin
  Clipped := Value;
end;

function TTeeMarksHelper.GetTeeStyle: Integer;
begin
  // TAChart: smsCustom, smsNone, smsValue ...; TeeChart: smsValue ...
  Result := Ord(Style) - Ord(smsValue);
  if Result < 0 then Result := 0;
end;

procedure TTeeMarksHelper.SetTeeStyle(Value: Integer);
begin
  if (Value >= 0) and (Value + Ord(smsValue) <= Ord(High(TSeriesMarksStyle))) then
    Style := TSeriesMarksStyle(Value + Ord(smsValue));
end;

{ TTeePointerHelper }

function TTeePointerHelper.GetColor: TColor;
begin
  Result := Brush.Color;
end;

procedure TTeePointerHelper.SetColor(Value: TColor);
begin
  Brush.Color := Value;
end;

function TTeePointerHelper.GetSize: Integer;
begin
  Result := HorizSize;
end;

procedure TTeePointerHelper.SetSize(Value: Integer);
begin
  HorizSize := Value;
  VertSize := Value;
end;

function TTeePointerHelper.GetTeeStyle: Integer;
var
  I: Integer;
begin
  for I := 0 to High(TeePointerStyles) do
    if TeePointerStyles[I] = Style then Exit(I);
  Result := 0;
end;

procedure TTeePointerHelper.SetTeeStyle(Value: Integer);
begin
  if (Value >= 0) and (Value <= High(TeePointerStyles)) then
    Style := TeePointerStyles[Value]
  else
    Style := psRectangle;
end;

end.
