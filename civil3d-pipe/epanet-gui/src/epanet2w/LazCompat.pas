unit LazCompat;

{-------------------------------------------------------------------}
{   Lazarus port helper unit (not part of the original EPANET2W).   }
{   Fills Delphi/FPC gaps that the original sources rely on:        }
{   - HtmlHelp (Delphi Winapi.HtmlHelp) -> HtmlHelpW wrapper so     }
{     help files in non-ASCII folders still open.                   }
{   - AnsiOf: converts LCL UTF-8 strings to the Windows ANSI code   }
{     page, which is what Delphi's AnsiString() cast produced and   }
{     what epanet2.dll expects for file names and IDs.              }
{-------------------------------------------------------------------}

{$mode delphi}

interface

uses
  Windows, SysUtils, Classes, Controls, Graphics, Forms, ImgList;

const
  HH_DISPLAY_TOC   = $0001;
  HH_DISPLAY_INDEX = $0002;
  HH_HELP_CONTEXT  = $000F;
  HH_CLOSE_ALL     = $0012;

function HtmlHelp(hwndCaller: HWND; const FileName: String; uCommand: UINT;
  dwData: DWORD_PTR): HWND;

function AnsiOf(const S: String): RawByteString;
function FromAnsi(const S: RawByteString): String;

{ Delphi 10 reads and writes text files (TextFile, TStrings.LoadFromFile /
  SaveToFile without an encoding) in the Windows ANSI code page, while
  Lazarus strings are UTF-8. AnsiText makes a text file convert to/from the
  ANSI code page like Delphi; AnsiEncoding is that code page as TEncoding. }
procedure AnsiText(var F: TextFile);
function AnsiEncoding: TEncoding;

{ Delphi's Format('%.<Prec>g') of one number: fixed notation unless the
  number needs more than Prec digits before the point or is below 0.0001,
  then e.g. "3.704E-005" (FPC switches to scientific notation later). }
function DelphiFormatG(V: Extended; Prec: Integer): String;

{ Delphi's Printer.Handle (printer device context). }
function PrinterHandle: HDC;

{ LCL (win32) bug: right after an MDI child window is created, LCL copies
  its GetWindowRect (screen coordinates) back into the form's bounds, which
  are MDI-client coordinates, so every MDI child is pushed right/down by the
  MDI client's screen position. Called from each MDI child's CreateWnd to
  move it back to where Windows (or the form's own code) put it. }
procedure FixMDIChildBounds(F: TCustomForm);

{ VCL and LCL differ in what TForm.Width/Height mean: the VCL uses the
  whole window (with border and caption), LCL only the inside. These give
  and set a form's size the VCL way, for code that sizes windows itself. }
function VCLWidth(F: TCustomForm): Integer;
function VCLHeight(F: TCustomForm): Integer;
procedure SetVCLBounds(F: TCustomForm; ALeft, ATop, AWidth, AHeight: Integer);

{ Disabled toolbar images like the native Windows toolbar used by the VCL
  draws them (a light gray: one third of the gray level blended with the
  button face); LCL would only desaturate them, leaving black lines black. }
function MakeDisabledImages(Src: TCustomImageList; AOwner: TComponent): TImageList;

type
  { VCL's old THeader control (Vcl.ExtCtrls), used by the PropEdit
    component for its "Property | Value" column header. The width of each
    section is kept in Sections.Objects[]; the last section always fills
    the remaining client width, as in the VCL. }
  TSectionEvent = procedure(Sender: TObject; ASection, AWidth: Integer)
    of object;

  THeader = class(TCustomControl)
  private
    FSections: TStringList;
    FAllowResize: Boolean;
    FOnSizing: TSectionEvent;
    FOnSized: TSectionEvent;
    FDragSection: Integer;
    FDragOffset: Integer;
    function GetWidth(X: Integer): Integer;
    procedure SetWidth(X: Integer; Value: Integer);
    function GetSections: TStrings;
    procedure SetSections(Value: TStrings);
    procedure SectionsChanged(Sender: TObject);
    function BorderAt(X: Integer): Integer;
  protected
    procedure Paint; override;
    procedure MouseDown(Button: TMouseButton; Shift: TShiftState;
      X, Y: Integer); override;
    procedure MouseMove(Shift: TShiftState; X, Y: Integer); override;
    procedure MouseUp(Button: TMouseButton; Shift: TShiftState;
      X, Y: Integer); override;
  public
    constructor Create(AOwner: TComponent); override;
    destructor Destroy; override;
    property SectionWidth[X: Integer]: Integer read GetWidth write SetWidth;
  published
    property Align;
    property AllowResize: Boolean read FAllowResize write FAllowResize
      default True;
    property Font;
    property Sections: TStrings read GetSections write SetSections;
    property OnSizing: TSectionEvent read FOnSizing write FOnSizing;
    property OnSized: TSectionEvent read FOnSized write FOnSized;
  end;

implementation

uses
  LazUTF8, Printers, OSPrinters, IntfGraphics, FPImage, Math;

function DelphiFormatG(V: Extended; Prec: Integer): String;
var
  E, P: Integer;
  Mant, Ex: String;
begin
  if V = 0 then Exit('0');
  // V = 0.ddd x 10^E
  E := Floor(Log10(Abs(V))) + 1;
  if (E > Prec) or (E < -3) then
  begin
    Result := FloatToStrF(V, ffExponent, Prec, 3, DefaultFormatSettings);
    P := Pos('E', Result);
    Mant := Copy(Result, 1, P - 1);
    Ex := Copy(Result, P, MaxInt);
    if Pos(DefaultFormatSettings.DecimalSeparator, Mant) > 0 then
    begin
      while (Mant <> '') and (Mant[Length(Mant)] = '0') do
        Delete(Mant, Length(Mant), 1);
      if (Mant <> '') and (Mant[Length(Mant)] = DefaultFormatSettings.DecimalSeparator) then
        Delete(Mant, Length(Mant), 1);
    end;
    Result := Mant + Ex;
  end
  else
    Result := FloatToStrF(V, ffGeneral, Prec, 0, DefaultFormatSettings);
end;

function PrinterHandle: HDC;
begin
  Result := TWinPrinter(Printer).Handle;
end;

type
  TMDIFix = class
    procedure Apply(Data: PtrInt);
  end;
  PMDIFixData = ^TMDIFixData;
  TMDIFixData = record
    Form: TCustomForm;
    Target: TRect;
  end;

var
  MDIFix: TMDIFix = nil;

var
  PendingForms: array of TCustomForm;
  PendingRects: array of TRect;

function PeekPending(F: TCustomForm; out R: TRect): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 0 to High(PendingForms) do
    if PendingForms[I] = F then
    begin
      R := PendingRects[I];
      Exit(True);
    end;
end;

function TakePending(F: TCustomForm; out R: TRect): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 0 to High(PendingForms) do
    if PendingForms[I] = F then
    begin
      R := PendingRects[I];
      PendingForms[I] := PendingForms[High(PendingForms)];
      PendingRects[I] := PendingRects[High(PendingRects)];
      SetLength(PendingForms, Length(PendingForms) - 1);
      SetLength(PendingRects, Length(PendingRects) - 1);
      Exit(True);
    end;
end;

procedure TMDIFix.Apply(Data: PtrInt);
var
  R: TRect;
  D: PMDIFixData;
  I: Integer;
  Alive: Boolean;
begin
  D := PMDIFixData(Data);
  TakePending(D^.Form, R);
  try
    Alive := False;
    for I := 0 to Screen.CustomFormCount - 1 do
      if Screen.CustomForms[I] = D^.Form then Alive := True;
    if Alive and D^.Form.HandleAllocated and
       (D^.Form.WindowState = wsNormal) then
      SetWindowPos(D^.Form.Handle, 0, D^.Target.Left, D^.Target.Top,
        D^.Target.Right - D^.Target.Left, D^.Target.Bottom - D^.Target.Top,
        SWP_NOZORDER or SWP_NOACTIVATE);
  finally
    Dispose(D);
  end;
end;

procedure FixMDIChildBounds(F: TCustomForm);
var
  D: PMDIFixData;
  Client: HWND;
  R: TRect;
begin
  if (F.FormStyle <> fsMDIChild) or not F.HandleAllocated then Exit;
  if F.WindowState <> wsNormal then
  begin
    TakePending(F, R);
    Exit;
  end;
  Client := GetParent(F.Handle);
  if Client = 0 then Exit;
  // At this point the window itself is where VCL would have put it (or
  // the form's code asked for a VCL-sized rectangle with SetVCLBounds);
  // only LCL's own copy of the bounds is wrong, and LCL applies that copy
  // a moment later. So put the window back once LCL has finished.
  New(D);
  D^.Form := F;
  if not PeekPending(F, D^.Target) then
  begin
    GetWindowRect(F.Handle, D^.Target);
    MapWindowPoints(0, Client, D^.Target, 2);
  end;
  if MDIFix = nil then MDIFix := TMDIFix.Create;
  Application.QueueAsyncCall(MDIFix.Apply, PtrInt(D));
end;

function FrameSize(F: TCustomForm): TSize;
var
  R: TRect;
  Style, ExStyle: DWORD;
begin
  // Computed from the border style (LCL's own Width/Height of an MDI child
  // are not reliable while the window is being created).
  ExStyle := 0;
  case F.BorderStyle of
    bsNone:        Style := 0;
    bsSingle:      Style := WS_CAPTION or WS_SYSMENU or WS_BORDER;
    bsDialog:      begin
                     Style := WS_CAPTION or WS_SYSMENU or DS_MODALFRAME;
                     ExStyle := WS_EX_DLGMODALFRAME;
                   end;
    bsToolWindow:  begin
                     Style := WS_CAPTION or WS_SYSMENU;
                     ExStyle := WS_EX_TOOLWINDOW;
                   end;
    bsSizeToolWin: begin
                     Style := WS_CAPTION or WS_SYSMENU or WS_THICKFRAME;
                     ExStyle := WS_EX_TOOLWINDOW;
                   end;
    else           Style := WS_OVERLAPPEDWINDOW;
  end;
  R := Rect(0, 0, 0, 0);
  AdjustWindowRectEx(R, Style, False, ExStyle);
  Result.cx := R.Right - R.Left;
  Result.cy := R.Bottom - R.Top;
end;

function VCLRect(F: TCustomForm; out R: TRect): Boolean;
var
  I: Integer;
begin
  // A size asked for with SetVCLBounds that is still waiting to be applied
  for I := 0 to High(PendingForms) do
    if PendingForms[I] = F then
    begin
      R := PendingRects[I];
      Exit(True);
    end;
  // Otherwise the real window rectangle
  Result := F.HandleAllocated and GetWindowRect(F.Handle, R);
end;

function VCLWidth(F: TCustomForm): Integer;
var
  R: TRect;
begin
  if VCLRect(F, R) then Result := R.Right - R.Left
  else Result := F.Width + FrameSize(F).cx;
end;

function VCLHeight(F: TCustomForm): Integer;
var
  R: TRect;
begin
  if VCLRect(F, R) then Result := R.Bottom - R.Top
  else Result := F.Height + FrameSize(F).cy;
end;

procedure SetVCLBounds(F: TCustomForm; ALeft, ATop, AWidth, AHeight: Integer);
var
  Fr: TSize;
  I: Integer;
begin
  if F.HandleAllocated and (F.WindowState = wsNormal) then
  begin
    // Window coordinates (MDI client coordinates for an MDI child)
    SetWindowPos(F.Handle, 0, ALeft, ATop, AWidth, AHeight,
      SWP_NOZORDER or SWP_NOACTIVATE);
    Exit;
  end;
  Fr := FrameSize(F);
  F.SetBounds(ALeft, ATop, AWidth - Fr.cx, AHeight - Fr.cy);
  if F.FormStyle = fsMDIChild then
  begin
    I := Length(PendingForms);
    SetLength(PendingForms, I + 1);
    SetLength(PendingRects, I + 1);
    PendingForms[I] := F;
    PendingRects[I] := Rect(ALeft, ATop, ALeft + AWidth, ATop + AHeight);
  end;
end;

function MakeDisabledImages(Src: TCustomImageList; AOwner: TComponent): TImageList;
var
  I, X, Y: Integer;
  Bmp: TBitmap;
  Img: TLazIntfImage;
  C: TFPColor;
  Face: TColor;
  FR, FG, FB, L, V: Integer;
begin
  Result := TImageList.Create(AOwner);
  Result.Width := Src.Width;
  Result.Height := Src.Height;
  Face := ColorToRGB(clBtnFace);
  FR := Red(Face); FG := Green(Face); FB := Blue(Face);
  for I := 0 to Src.Count - 1 do
  begin
    Bmp := TBitmap.Create;
    try
      Src.GetBitmap(I, Bmp);
      Img := Bmp.CreateIntfImage;
      try
        for Y := 0 to Img.Height - 1 do
          for X := 0 to Img.Width - 1 do
          begin
            C := Img.Colors[X, Y];
            if C.Alpha = 0 then Continue;
            L := (30 * (C.Red shr 8) + 59 * (C.Green shr 8) +
                  11 * (C.Blue shr 8)) div 100;
            V := L div 3;
            C.Red := (V + 2 * FR div 3) shl 8;
            C.Green := (V + 2 * FG div 3) shl 8;
            C.Blue := (V + 2 * FB div 3) shl 8;
            Img.Colors[X, Y] := C;
          end;
        Bmp.LoadFromIntfImage(Img);
      finally
        Img.Free;
      end;
      Result.Add(Bmp, nil);
    finally
      Bmp.Free;
    end;
  end;
end;

{ THeader }

const
  DefaultSectionWidth = 64;

constructor THeader.Create(AOwner: TComponent);
begin
  inherited Create(AOwner);
  FSections := TStringList.Create;
  FSections.OnChange := SectionsChanged;
  FAllowResize := True;
  FDragSection := -1;
  Width := 250;
  Height := 25;
end;

destructor THeader.Destroy;
begin
  FSections.Free;
  inherited Destroy;
end;

function THeader.GetSections: TStrings;
begin
  Result := FSections;
end;

procedure THeader.SetSections(Value: TStrings);
begin
  FSections.Assign(Value);
end;

procedure THeader.SectionsChanged(Sender: TObject);
var
  I: Integer;
begin
  FSections.OnChange := nil;
  try
    for I := 0 to FSections.Count - 1 do
      if FSections.Objects[I] = nil then
        FSections.Objects[I] := TObject(PtrInt(DefaultSectionWidth));
  finally
    FSections.OnChange := SectionsChanged;
  end;
  Invalidate;
end;

function THeader.GetWidth(X: Integer): Integer;
var
  I, W: Integer;
begin
  if X = FSections.Count - 1 then
  begin
    W := 0;
    for I := 0 to X - 1 do Inc(W, PtrInt(FSections.Objects[I]));
    Result := ClientWidth - W;
  end
  else if (X >= 0) and (X < FSections.Count - 1) then
    Result := PtrInt(FSections.Objects[X])
  else
    Result := 0;
end;

procedure THeader.SetWidth(X: Integer; Value: Integer);
begin
  if (X >= 0) and (X < FSections.Count) then
  begin
    if Value < 0 then Value := 0;
    FSections.OnChange := nil;
    try
      FSections.Objects[X] := TObject(PtrInt(Value));
    finally
      FSections.OnChange := SectionsChanged;
    end;
    Invalidate;
  end;
end;

function THeader.BorderAt(X: Integer): Integer;
var
  I, R: Integer;
begin
  Result := -1;
  R := 0;
  for I := 0 to FSections.Count - 2 do
  begin
    Inc(R, PtrInt(FSections.Objects[I]));
    if Abs(X - R) <= 2 then
    begin
      Result := I;
      Exit;
    end;
  end;
end;

procedure THeader.Paint;
var
  I, W: Integer;
  R: TRect;
begin
  with Canvas do
  begin
    Font := Self.Font;
    Brush.Color := clBtnFace;
    R := Rect(0, 0, 0, ClientHeight);
    I := 0;
    repeat
      if I < FSections.Count then W := GetWidth(I) else W := ClientWidth;
      R.Left := R.Right;
      Inc(R.Right, W);
      if (ClientWidth - R.Right < 2) or (I >= FSections.Count - 1) then
        R.Right := ClientWidth;
      FillRect(R);
      if I < FSections.Count then
        TextRect(Rect(R.Left + 1, R.Top + 1, R.Right - 1, R.Bottom - 1),
          R.Left + 3, (ClientHeight - TextHeight('Wg')) div 2, FSections[I]);
      DrawEdge(Handle, R, BDR_RAISEDINNER, BF_RECT);
      Inc(I);
    until R.Right >= ClientWidth;
  end;
end;

procedure THeader.MouseDown(Button: TMouseButton; Shift: TShiftState;
  X, Y: Integer);
var
  I, L: Integer;
begin
  inherited MouseDown(Button, Shift, X, Y);
  if (Button = mbLeft) and FAllowResize then
  begin
    FDragSection := BorderAt(X);
    if FDragSection >= 0 then
    begin
      L := 0;
      for I := 0 to FDragSection - 1 do Inc(L, PtrInt(FSections.Objects[I]));
      FDragOffset := L;
      MouseCapture := True;
    end;
  end;
end;

procedure THeader.MouseMove(Shift: TShiftState; X, Y: Integer);
var
  W: Integer;
begin
  inherited MouseMove(Shift, X, Y);
  if FDragSection >= 0 then
  begin
    W := X - FDragOffset;
    if W < 0 then W := 0;
    if FDragOffset + W > ClientWidth then W := ClientWidth - FDragOffset;
    SetWidth(FDragSection, W);
    Update;
    if Assigned(FOnSizing) then FOnSizing(Self, FDragSection, W);
  end
  else if FAllowResize and (BorderAt(X) >= 0) then
    Cursor := crHSplit
  else
    Cursor := crDefault;
end;

procedure THeader.MouseUp(Button: TMouseButton; Shift: TShiftState;
  X, Y: Integer);
var
  S: Integer;
begin
  inherited MouseUp(Button, Shift, X, Y);
  if FDragSection >= 0 then
  begin
    S := FDragSection;
    FDragSection := -1;
    MouseCapture := False;
    if Assigned(FOnSized) then FOnSized(Self, S, GetWidth(S));
  end;
end;

function HtmlHelpW(hwndCaller: HWND; pszFile: PWideChar; uCommand: UINT;
  dwData: DWORD_PTR): HWND; stdcall; external 'hhctrl.ocx' name 'HtmlHelpW';

function HtmlHelp(hwndCaller: HWND; const FileName: String; uCommand: UINT;
  dwData: DWORD_PTR): HWND;
var
  W: UnicodeString;
begin
  W := UTF8Decode(FileName);
  Result := HtmlHelpW(hwndCaller, PWideChar(W), uCommand, dwData);
end;

function AnsiOf(const S: String): RawByteString;
begin
  Result := UTF8ToWinCP(S);
end;

function FromAnsi(const S: RawByteString): String;
begin
  Result := WinCPToUTF8(S);
end;

var
  FAnsiEncoding: TEncoding = nil;

procedure AnsiText(var F: TextFile);
begin
  SetTextCodePage(F, Windows.GetACP);
end;

function AnsiEncoding: TEncoding;
begin
  if FAnsiEncoding = nil then
    FAnsiEncoding := TEncoding.GetEncoding(Windows.GetACP);
  Result := FAnsiEncoding;
end;

finalization
  MDIFix.Free;
  FAnsiEncoding.Free;

end.
