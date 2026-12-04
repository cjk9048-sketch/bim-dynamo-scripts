unit LazMetafile;

{-------------------------------------------------------------------}
{   Lazarus port helper unit (not part of the original EPANET2W).   }
{                                                                   }
{   Windows enhanced metafile classes with the same interface and   }
{   behaviour as the VCL's TMetafile / TMetafileCanvas, which LCL   }
{   does not provide. Used by Xprinter (page storage for print      }
{   preview), the map/contour "Copy To" and "Export" commands and   }
{   for .emf/.wmf backdrop pictures.                                }
{                                                                   }
{   The metafile frame is kept in 0.01 mm; Width/Height are in      }
{   screen pixels (converted with the screen's HORZSIZE/HORZRES).   }
{-------------------------------------------------------------------}

{$mode delphi}

interface

uses
  Windows, Classes, SysUtils, Graphics, LCLType, Forms;

type
  TMetafile = class(TGraphic)
  private
    FHandle: HENHMETAFILE;
    FWidth: Integer;      // 0.01 mm when FInch = 0, else WMF units
    FHeight: Integer;
    FInch: Word;          // units per inch of a placeable WMF (0 for EMF)
    FEnhanced: Boolean;
    function GetMMWidth: Integer;
    function GetMMHeight: Integer;
    procedure SetMMWidth(Value: Integer);
    procedure SetMMHeight(Value: Integer);
    procedure SetHandle(Value: HENHMETAFILE);
    procedure ReadEMFStream(Stream: TStream);
    procedure ReadWMFStream(Stream: TStream; Length: Longint);
    procedure WriteEMFStream(Stream: TStream);
    procedure WriteWMFStream(Stream: TStream);
  protected
    procedure Draw(ACanvas: TCanvas; const Rect: TRect); override;
    function GetEmpty: Boolean; override;
    function GetHeight: Integer; override;
    function GetWidth: Integer; override;
    function GetTransparent: Boolean; override;
    procedure SetHeight(Value: Integer); override;
    procedure SetWidth(Value: Integer); override;
    procedure SetTransparent(Value: Boolean); override;
  public
    constructor Create; override;
    destructor Destroy; override;
    procedure Assign(Source: TPersistent); override;
    procedure Clear; override;
    procedure LoadFromStream(Stream: TStream); override;
    procedure SaveToStream(Stream: TStream); override;
    procedure CopyToClipboard;
    class function GetFileExtensions: string; override;
    property Handle: HENHMETAFILE read FHandle write SetHandle;
    property MMWidth: Integer read GetMMWidth write SetMMWidth;
    property MMHeight: Integer read GetMMHeight write SetMMHeight;
    property Enhanced: Boolean read FEnhanced write FEnhanced;
  end;

  TMetafileCanvas = class(TCanvas)
  private
    FMetafile: TMetafile;
  public
    constructor Create(AMetafile: TMetafile; ReferenceDevice: HDC);
    constructor CreateWithComment(AMetafile: TMetafile; ReferenceDevice: HDC;
      const CreatedBy, Description: String);
    destructor Destroy; override;
  end;

implementation

const
  HundredthMMPerInch = 2540;
  WMFKey = Integer($9AC6CDD7);

type
  TMetafileHeader = packed record
    Key: Longint;
    Handle: SmallInt;
    Box: packed record Left, Top, Right, Bottom: SmallInt; end;
    Inch: Word;
    Reserved: Longint;
    CheckSum: Word;
  end;

function ScreenLogPixels: Integer;
var
  DC: HDC;
begin
  DC := GetDC(0);
  Result := GetDeviceCaps(DC, LOGPIXELSY);
  ReleaseDC(0, DC);
end;

{ 0.01 mm per screen pixel, as GDI uses it for an enhanced metafile made
  with the screen as reference device (HORZSIZE/HORZRES, VERTSIZE/VERTRES).
  Width/Height of a metafile and its frame are converted with these, so
  that a picture drawn in pixels on a TMetafileCanvas fills its frame. }
function HundredthMMPerPixel(Horz: Boolean): Double;
var
  DC: HDC;
begin
  DC := GetDC(0);
  if Horz then
    Result := GetDeviceCaps(DC, HORZSIZE) * 100 / GetDeviceCaps(DC, HORZRES)
  else
    Result := GetDeviceCaps(DC, VERTSIZE) * 100 / GetDeviceCaps(DC, VERTRES);
  ReleaseDC(0, DC);
end;

function ComputeAldusChecksum(var WMF: TMetafileHeader): Word;
type
  PWord = ^Word;
var
  pW: PWord;
  pEnd: PWord;
begin
  Result := 0;
  pW := @WMF;
  pEnd := @WMF.CheckSum;
  while PtrUInt(pW) < PtrUInt(pEnd) do
  begin
    Result := Result xor pW^;
    Inc(pW);
  end;
end;

{ TMetafile }

constructor TMetafile.Create;
begin
  inherited Create;
  FEnhanced := True;
end;

destructor TMetafile.Destroy;
begin
  Clear;
  inherited Destroy;
end;

procedure TMetafile.Clear;
begin
  if FHandle <> 0 then DeleteEnhMetaFile(FHandle);
  FHandle := 0;
  FWidth := 0;
  FHeight := 0;
  FInch := 0;
end;

procedure TMetafile.Assign(Source: TPersistent);
begin
  if Source is TMetafile then
  begin
    Clear;
    if TMetafile(Source).FHandle <> 0 then
      FHandle := CopyEnhMetaFile(TMetafile(Source).FHandle, nil);
    FWidth := TMetafile(Source).FWidth;
    FHeight := TMetafile(Source).FHeight;
    FInch := TMetafile(Source).FInch;
    FEnhanced := TMetafile(Source).FEnhanced;
    Changed(Self);
  end
  else if Source = nil then
  begin
    Clear;
    Changed(Self);
  end
  else inherited Assign(Source);
end;

function TMetafile.GetMMWidth: Integer;
begin
  if FInch = 0 then Result := FWidth
  else Result := MulDiv(FWidth, HundredthMMPerInch, FInch);
end;

function TMetafile.GetMMHeight: Integer;
begin
  if FInch = 0 then Result := FHeight
  else Result := MulDiv(FHeight, HundredthMMPerInch, FInch);
end;

procedure TMetafile.SetMMWidth(Value: Integer);
begin
  FInch := 0;
  if FWidth <> Value then
  begin
    FWidth := Value;
    Changed(Self);
  end;
end;

procedure TMetafile.SetMMHeight(Value: Integer);
begin
  FInch := 0;
  if FHeight <> Value then
  begin
    FHeight := Value;
    Changed(Self);
  end;
end;

function TMetafile.GetWidth: Integer;
begin
  if FInch = 0 then
    Result := Round(FWidth / HundredthMMPerPixel(True))
  else
    Result := MulDiv(FWidth, ScreenLogPixels, FInch);
end;

function TMetafile.GetHeight: Integer;
begin
  if FInch = 0 then
    Result := Round(FHeight / HundredthMMPerPixel(False))
  else
    Result := MulDiv(FHeight, ScreenLogPixels, FInch);
end;

procedure TMetafile.SetWidth(Value: Integer);
begin
  if FInch = 0 then
    SetMMWidth(Round(Value * HundredthMMPerPixel(True)))
  else
    FWidth := MulDiv(Value, FInch, ScreenLogPixels);
end;

procedure TMetafile.SetHeight(Value: Integer);
begin
  if FInch = 0 then
    SetMMHeight(Round(Value * HundredthMMPerPixel(False)))
  else
    FHeight := MulDiv(Value, FInch, ScreenLogPixels);
end;

function TMetafile.GetEmpty: Boolean;
begin
  Result := FHandle = 0;
end;

function TMetafile.GetTransparent: Boolean;
begin
  Result := True;
end;

procedure TMetafile.SetTransparent(Value: Boolean);
begin
  { Metafiles are always drawn transparently }
end;

procedure TMetafile.SetHandle(Value: HENHMETAFILE);
var
  Header: TEnhMetaHeader;
begin
  if (Value <> 0) and
     (GetEnhMetaFileHeader(Value, SizeOf(Header), @Header) = 0) then
    raise EInvalidGraphic.Create('Invalid metafile');
  if FHandle <> 0 then DeleteEnhMetaFile(FHandle);
  FHandle := Value;
  FInch := 0;
  if FHandle <> 0 then
  begin
    FWidth := Header.rclFrame.Right - Header.rclFrame.Left;
    FHeight := Header.rclFrame.Bottom - Header.rclFrame.Top;
  end;
  Changed(Self);
end;

procedure TMetafile.Draw(ACanvas: TCanvas; const Rect: TRect);
var
  R: TRect;
begin
  if FHandle = 0 then Exit;
  R := Rect;
  Dec(R.Right);   // Metafile rect includes right and bottom coords
  Dec(R.Bottom);
  PlayEnhMetaFile(ACanvas.Handle, FHandle, R);
end;

procedure TMetafile.ReadEMFStream(Stream: TStream);
var
  Header: TEnhMetaHeader;
  Buf: array of Byte;
begin
  FillChar(Header, SizeOf(Header), 0);
  Stream.ReadBuffer(Header, SizeOf(Header));
  if (Header.iType <> EMR_HEADER) or (Header.dSignature <> ENHMETA_SIGNATURE)
  then raise EInvalidGraphic.Create('Invalid metafile');
  SetLength(Buf, Header.nBytes);
  Move(Header, Buf[0], SizeOf(Header));
  Stream.ReadBuffer(Buf[SizeOf(Header)], Header.nBytes - SizeOf(Header));
  SetHandle(SetEnhMetaFileBits(Header.nBytes, @Buf[0]));
  FEnhanced := True;
end;

procedure TMetafile.ReadWMFStream(Stream: TStream; Length: Longint);
var
  WMF: TMetafileHeader;
  Buf: array of Byte;
  MFP: TMetaFilePict;
  Size: Longint;
  EMF: HENHMETAFILE;
begin
  Stream.ReadBuffer(WMF, SizeOf(WMF));
  if (WMF.Key <> WMFKey) or (ComputeAldusChecksum(WMF) <> WMF.CheckSum) then
    raise EInvalidGraphic.Create('Invalid metafile');
  Size := Length - SizeOf(WMF);
  SetLength(Buf, Size);
  Stream.ReadBuffer(Buf[0], Size);
  MFP.mm := MM_ANISOTROPIC;
  MFP.xExt := 0;
  MFP.yExt := 0;
  MFP.hmf := 0;
  EMF := SetWinMetaFileBits(Size, @Buf[0], 0, MFP);
  if EMF = 0 then raise EInvalidGraphic.Create('Invalid metafile');
  if FHandle <> 0 then DeleteEnhMetaFile(FHandle);
  FHandle := EMF;
  FWidth := WMF.Box.Right - WMF.Box.Left;
  FHeight := WMF.Box.Bottom - WMF.Box.Top;
  FInch := WMF.Inch;
  FEnhanced := False;
  Changed(Self);
end;

procedure TMetafile.LoadFromStream(Stream: TStream);
var
  Key: Longint;
  Pos: Int64;
begin
  Pos := Stream.Position;
  Stream.ReadBuffer(Key, SizeOf(Key));
  Stream.Position := Pos;
  if Key = WMFKey then
    ReadWMFStream(Stream, Stream.Size - Pos)
  else
    ReadEMFStream(Stream);
end;

procedure TMetafile.WriteEMFStream(Stream: TStream);
var
  Size: UINT;
  Buf: array of Byte;
begin
  if FHandle = 0 then Exit;
  Size := GetEnhMetaFileBits(FHandle, 0, nil);
  SetLength(Buf, Size);
  GetEnhMetaFileBits(FHandle, Size, @Buf[0]);
  Stream.WriteBuffer(Buf[0], Size);
end;

procedure TMetafile.WriteWMFStream(Stream: TStream);
var
  WMF: TMetafileHeader;
  Size: UINT;
  Buf: array of Byte;
  DC: HDC;
  Inch: Integer;
begin
  if FHandle = 0 then Exit;
  DC := GetDC(0);
  try
    Size := GetWinMetaFileBits(FHandle, 0, nil, MM_ANISOTROPIC, DC);
    SetLength(Buf, Size);
    GetWinMetaFileBits(FHandle, Size, @Buf[0], MM_ANISOTROPIC, DC);
  finally
    ReleaseDC(0, DC);
  end;
  Inch := FInch;
  if Inch = 0 then Inch := 96;
  FillChar(WMF, SizeOf(WMF), 0);
  WMF.Key := WMFKey;
  WMF.Inch := Inch;
  WMF.Box.Right := MulDiv(MMWidth, Inch, HundredthMMPerInch);
  WMF.Box.Bottom := MulDiv(MMHeight, Inch, HundredthMMPerInch);
  WMF.CheckSum := ComputeAldusChecksum(WMF);
  Stream.WriteBuffer(WMF, SizeOf(WMF));
  Stream.WriteBuffer(Buf[0], Size);
end;

procedure TMetafile.SaveToStream(Stream: TStream);
begin
  if FEnhanced then WriteEMFStream(Stream)
  else WriteWMFStream(Stream);
end;

procedure TMetafile.CopyToClipboard;
var
  Wnd: HWND;
begin
  if FHandle = 0 then Exit;
  Wnd := 0;
  if Application.MainForm <> nil then Wnd := Application.MainForm.Handle;
  if not OpenClipboard(Wnd) then Exit;
  try
    EmptyClipboard;
    SetClipboardData(CF_ENHMETAFILE, CopyEnhMetaFile(FHandle, nil));
  finally
    CloseClipboard;
  end;
end;

class function TMetafile.GetFileExtensions: string;
begin
  Result := 'emf;wmf';
end;

{ TMetafileCanvas }

constructor TMetafileCanvas.Create(AMetafile: TMetafile; ReferenceDevice: HDC);
begin
  CreateWithComment(AMetafile, ReferenceDevice, '', '');
end;

constructor TMetafileCanvas.CreateWithComment(AMetafile: TMetafile;
  ReferenceDevice: HDC; const CreatedBy, Description: String);
var
  RefDC: HDC;
  R: TRect;
  Temp: HDC;
  Desc: UnicodeString;
  P: PWideChar;
begin
  inherited Create;
  FMetafile := AMetafile;
  RefDC := ReferenceDevice;
  if ReferenceDevice = 0 then RefDC := GetDC(0);
  try
    if FMetafile.MMWidth = 0 then
      if FMetafile.Width = 0 then
        FMetafile.MMWidth := GetDeviceCaps(RefDC, HORZSIZE) * 100
      else
        FMetafile.MMWidth := MulDiv(FMetafile.Width,
          GetDeviceCaps(RefDC, HORZSIZE) * 100, GetDeviceCaps(RefDC, HORZRES));
    if FMetafile.MMHeight = 0 then
      if FMetafile.Height = 0 then
        FMetafile.MMHeight := GetDeviceCaps(RefDC, VERTSIZE) * 100
      else
        FMetafile.MMHeight := MulDiv(FMetafile.Height,
          GetDeviceCaps(RefDC, VERTSIZE) * 100, GetDeviceCaps(RefDC, VERTRES));
    R := Rect(0, 0, FMetafile.MMWidth, FMetafile.MMHeight);
    if (Length(CreatedBy) > 0) or (Length(Description) > 0) then
    begin
      Desc := UTF8Decode(CreatedBy) + #0 + UTF8Decode(Description) + #0#0;
      P := PWideChar(Desc);
    end
    else
      P := nil;
    Temp := CreateEnhMetaFileW(RefDC, nil, @R, P);
    if Temp = 0 then raise EInvalidGraphic.Create('Could not create metafile');
    Handle := Temp;
  finally
    if ReferenceDevice = 0 then ReleaseDC(0, RefDC);
  end;
end;

destructor TMetafileCanvas.Destroy;
var
  Temp: HDC;
begin
  Temp := Handle;
  Handle := 0;
  FMetafile.Handle := CloseEnhMetaFile(Temp);
  inherited Destroy;
end;

initialization
  TPicture.RegisterFileFormat('emf', 'Enhanced Metafiles', TMetafile);
  TPicture.RegisterFileFormat('wmf', 'Metafiles', TMetafile);

finalization
  TPicture.UnregisterGraphicClass(TMetafile);

end.
