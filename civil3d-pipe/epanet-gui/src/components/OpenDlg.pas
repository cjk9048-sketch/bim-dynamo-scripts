{
   TOpenTxtFileDialog Component
   *****************************

   A Delphi component that implements an Open File common dialog
   control with a preview window that displays the first few lines
   of the file selected to be opened. It is derived from the
   TOpenDialog control using the Delphi TOpenPictureDialog component
   as a model.

   The WordWrap property determines if text in the preview window is
   word wrapped or not. An OnPreview event is available that allows
   one to customize the text displayed in the preview window.

   Version: 1.0
   Author:  L. Rossman
   Date:    3/30/00
            9/5/05
            4/18/14
}

unit OpenDlg;

{$R-}

interface

uses Messages, Windows, SysUtils, Classes, Controls, StdCtrls, Graphics,
  ExtCtrls, Buttons, Dialogs, ExtDlgs, LazCompat;

const
  MAXLINES = 50;

type

  TPreviewEvent = procedure(Sender: TObject; Fname: String; var S: String;
    var WW: Boolean) of Object;

{ TOpenTxtFileDialog }

  TOpenTxtFileDialog = class(TOpenDialog)
  private
    FPreviewPanel: TPanel;
    FShowPreview: Boolean;
    FTextFileLabel: TLabel;
    FTextPanel: TPanel;
    FTextLabel: TLabel;
    FWordWrap:  Boolean;
    FOnPreview: TPreviewEvent;
  protected
    procedure DoClose; override;
    procedure DoSelectionChange; override;
    procedure DoShow; override;
    procedure SetShowPreview(Value: Boolean);
    procedure SetWordWrap(Value: Boolean);
    {$IFDEF FPC}
    procedure PlacePreview(Wnd: HWND);
    {$ENDIF}
  public
    constructor Create(AOwner: TComponent); override;
    destructor Destroy; override;
    function Execute: Boolean; override;
  published
    property OnPreview: TPreviewEvent read FOnPreview write FOnPreview;
    property ShowPreview: Boolean read FShowPreview write SetShowPreview;
    property WordWrap:  Boolean read FWordWrap write SetWordWrap;
  end;

  procedure Register;

implementation

uses
  CommDlg, Forms {$IFDEF FPC}, LazUTF8{$ENDIF};

{ TOpenTxtFileDialog }

//{$R EXTDLGS.RES}
{$IFNDEF FPC}{$R 'OpenDlg.dcr'}{$ENDIF}

constructor TOpenTxtFileDialog.Create(AOwner: TComponent);
begin
  inherited Create(AOwner);
  //Filter := GraphicFilter(TGraphic);
  //Options := Options - [ofEnableSizing];                                     //(4/18/14)
  FShowPreview := True;
  FWordWrap := False;
  FOnPreview := nil;
  FPreviewPanel := TPanel.Create(Self);
  with FPreviewPanel do
  begin
    Name := 'PreviewPanel';
    Caption := '';
    //SetBounds(204, 5, 169, 200);                                             //(4/18/14)
    Align := alRight;                                                          //(4/18/14)
    BevelOuter := bvNone;
    BorderWidth := 6;
    TabOrder := 1;
    FTextFileLabel := TLabel.Create(Self);
    with FTextFileLabel do
    begin
      Name := 'TextFileLabel';
      Caption := 'Preview';                                                    //(4/18/14)
      SetBounds(6, 6, 157, 23);
      Align := alTop;
      AutoSize := False;
      Parent := FPreviewPanel;
    end;
    FTextPanel := TPanel.Create(Self);
    with FTextPanel do
    begin
      Name := 'TextPanel';
      Caption := '';
      SetBounds(6, 29, 157, 145);
      Align := alClient;
      BevelInner := bvRaised;
      BevelOuter := bvLowered;
      Color := clWindow;
      TabOrder := 0;
      Parent := FPreviewPanel;
      ParentBackground := False;
      FTextLabel := TLabel.Create(Self);
      with FTextLabel do
      begin
        Name := 'TextLabel';
        Caption := '';
        //Color := clWindow;
        Align := alClient;
        AutoSize := False;
        Font.Name := 'Courier New';                                            //(4/18/14)
        Font.Size := 8;                                                        //(4/18/14)
        WordWrap := FWordWrap;
        Parent := FTextPanel;
        ParentColor := True;
      end;
    end;
  end;
end;

destructor TOpenTxtFileDialog.Destroy;
begin
  FTextLabel.Free;
  FTextPanel.Free;
  FTextFileLabel.Free;
  FPreviewPanel.Free;
  inherited Destroy;
end;

procedure TOpenTxtFileDialog.SetShowPreview(Value: Boolean);
begin
  if FShowPreview <> Value then
  begin
    FShowPreview := Value;
  end;
end;

procedure TOpenTxtFileDialog.SetWordWrap(Value: Boolean);
begin
  if FWordWrap <> Value then
  begin
    FWordWrap := Value;
    FTextLabel.WordWrap := Value;
  end;
end;

procedure TOpenTxtFileDialog.DoSelectionChange;
var
  F: TextFile;
  S: String;
  Line: String;
  LineCount: Integer;
  FullName: String;
  ValidTextFile: Boolean;
  WW: Boolean;

  function ValidFile(const FileName: string): Boolean;
  begin
    Result := GetFileAttributes(PChar(FileName)) <> $FFFFFFFF;
  end;

begin
  S := '';
  WW := FWordWrap;
  FullName := FileName;
  ValidTextFile := FileExists(FullName) and ValidFile(FullName);
  if ValidTextFile and FShowPreview then
  begin
    if Assigned(FOnPreview) then FOnPreview(self, FullName, S, WW);
    if S = '' then
    try
      WW := FWordWrap;
      AssignFile(F,Fullname); {$IFDEF FPC}LazCompat.AnsiText(F);{$ENDIF}
      {$I-}
      Reset(F);
      {$I+}
      if (IOResult = 0) then
      try
        LineCount := 0;
        while (LineCount < MAXLINES) and (not EOF(F)) do
        begin
          ReadLn(F,Line);
          S := S + Line + #13;
          Inc(LineCount);
        end;
      except
        ValidTextFile := False;
      end;
    finally
      CloseFile(F);
    end;
  end;
  FTextLabel.WordWrap := WW;
  if not ValidTextFile then
    FTextLabel.Caption := ''
  else
    FTextLabel.Caption := S;
  inherited DoSelectionChange;
end;

procedure TOpenTxtFileDialog.DoClose;
begin
  inherited DoClose;
  FTextLabel.Caption := '';
  { Hide any hint windows left behind }
//  Application.HideHint;
end;

{$IFDEF FPC}
{ Lazarus port: LCL's TOpenDialog uses the Vista IFileDialog on Windows,
  which cannot host the text preview panel. The original Delphi component
  shows the Explorer-style dialog with a custom template (Template :=
  'DLGTEMPLATE'), so this port calls GetOpenFileNameW directly with the same
  kind of template (LCL's LAZ_PIC_DIALOG_TEMPLATE: an stc32 area with free
  space on its right) and a hook procedure that places the preview panel and
  forwards the selection changes, as the VCL does. }

function GetOpenFileNameW(var OFN: TOpenFileNameW): BOOL; stdcall;
  external 'comdlg32.dll' name 'GetOpenFileNameW';

function TxtDlgHook(Wnd: HWND; Msg: UINT; WParam: WPARAM;
  LParam: LPARAM): UINT_PTR; stdcall;
var
  Dlg: TOpenTxtFileDialog;
  Buf: array[0..1023] of WideChar;
begin
  Result := 0;
  if Msg = WM_INITDIALOG then
  begin
    Dlg := TOpenTxtFileDialog(POpenFileNameW(LParam)^.lCustData);
    SetWindowLongPtr(Wnd, GWLP_USERDATA, LONG_PTR(Dlg));
    Dlg.PlacePreview(Wnd);
    Exit;
  end;
  Dlg := TOpenTxtFileDialog(GetWindowLongPtr(Wnd, GWLP_USERDATA));
  if Dlg = nil then Exit;
  case Msg of
    WM_SIZE:
      Dlg.PlacePreview(Wnd);
    WM_DESTROY:
      Dlg.FPreviewPanel.ParentWindow := 0;
    WM_NOTIFY:
      case POFNotifyW(LParam)^.hdr.code of
        CDN_INITDONE:
          Dlg.DoShow;
        CDN_SELCHANGE:
          begin
            FillChar(Buf, SizeOf(Buf), 0);
            if SendMessageW(GetParent(Wnd), CDM_GETFILEPATH, Length(Buf),
              Windows.LPARAM(@Buf[0])) > 0
            then Dlg.FileName := UTF8Encode(UnicodeString(PWideChar(@Buf[0])))
            else Dlg.FileName := '';
            Dlg.DoSelectionChange;
          end;
      end;
  end;
end;

procedure TOpenTxtFileDialog.PlacePreview(Wnd: HWND);
var
  PreviewRect, StaticRect: TRect;
  Stc: HWND;
begin
  { Set preview area to entire dialog }
  GetClientRect(Wnd, PreviewRect);
  { Move preview area to right of static area (stc32) }
  Stc := GetDlgItem(Wnd, 1119);
  if Stc <> 0 then
  begin
    GetWindowRect(Stc, StaticRect);
    MapWindowPoints(0, Wnd, StaticRect, 2);
    PreviewRect.Left := StaticRect.Right;
  end;
  Inc(PreviewRect.Top, 4);
  if FPreviewPanel.ParentWindow <> Wnd then
    FPreviewPanel.ParentWindow := Wnd;
  FPreviewPanel.BoundsRect := PreviewRect;
  FPreviewPanel.Visible := True;
end;

procedure TOpenTxtFileDialog.DoShow;
begin
  inherited DoShow;
end;

function TOpenTxtFileDialog.Execute : Boolean;
var
  OFN: TOpenFileNameW;
  FileBuf: array of WideChar;
  WFilter, WTitle, WInitDir, WDefExt, WFile: UnicodeString;
  I: Integer;

  procedure AddFlag(Opt: TOpenOption; Flag: DWORD);
  begin
    if Opt in Options then OFN.Flags := OFN.Flags or Flag;
  end;

begin
  if not FShowPreview then
  begin
    Result := inherited Execute;
    Exit;
  end;
  WFilter := UTF8Decode(Filter);
  for I := 1 to Length(WFilter) do
    if WFilter[I] = '|' then WFilter[I] := #0;
  WFilter := WFilter + #0#0;
  WTitle := UTF8Decode(Title);
  WInitDir := UTF8Decode(InitialDir);
  WDefExt := UTF8Decode(DefaultExt);
  if (WDefExt <> '') and (WDefExt[1] = '.') then Delete(WDefExt, 1, 1);
  WFile := UTF8Decode(FileName);
  SetLength(FileBuf, 32768);
  FillChar(FileBuf[0], Length(FileBuf) * SizeOf(WideChar), 0);
  if Length(WFile) < Length(FileBuf) then
    Move(PWideChar(WFile)^, FileBuf[0], Length(WFile) * SizeOf(WideChar));

  FillChar(OFN, SizeOf(OFN), 0);
  OFN.lStructSize := SizeOf(OFN);
  if Screen.ActiveCustomForm <> nil then
    OFN.hwndOwner := Screen.ActiveCustomForm.Handle
  else if Application.MainForm <> nil then
    OFN.hwndOwner := Application.MainForm.Handle;
  OFN.hInstance := HInstance;
  OFN.lpstrFilter := PWideChar(WFilter);
  OFN.nFilterIndex := FilterIndex;
  OFN.lpstrFile := @FileBuf[0];
  OFN.nMaxFile := Length(FileBuf);
  if WInitDir <> '' then OFN.lpstrInitialDir := PWideChar(WInitDir);
  if WTitle <> '' then OFN.lpstrTitle := PWideChar(WTitle);
  if WDefExt <> '' then OFN.lpstrDefExt := PWideChar(WDefExt);
  OFN.Flags := OFN_EXPLORER or OFN_ENABLEHOOK or OFN_ENABLETEMPLATE;
  AddFlag(ofReadOnly, OFN_READONLY);
  AddFlag(ofOverwritePrompt, OFN_OVERWRITEPROMPT);
  AddFlag(ofHideReadOnly, OFN_HIDEREADONLY);
  AddFlag(ofNoChangeDir, OFN_NOCHANGEDIR);
  AddFlag(ofShowHelp, OFN_SHOWHELP);
  AddFlag(ofNoValidate, OFN_NOVALIDATE);
  AddFlag(ofAllowMultiSelect, OFN_ALLOWMULTISELECT);
  AddFlag(ofPathMustExist, OFN_PATHMUSTEXIST);
  AddFlag(ofFileMustExist, OFN_FILEMUSTEXIST);
  AddFlag(ofCreatePrompt, OFN_CREATEPROMPT);
  AddFlag(ofShareAware, OFN_SHAREAWARE);
  AddFlag(ofNoReadOnlyReturn, OFN_NOREADONLYRETURN);
  AddFlag(ofNoTestFileCreate, OFN_NOTESTFILECREATE);
  AddFlag(ofNoNetworkButton, OFN_NONETWORKBUTTON);
  AddFlag(ofNoDereferenceLinks, OFN_NODEREFERENCELINKS);
  AddFlag(ofEnableSizing, OFN_ENABLESIZING);
  OFN.lpTemplateName := 'LAZ_PIC_DIALOG_TEMPLATE';
  OFN.lpfnHook := @TxtDlgHook;
  OFN.lCustData := Windows.LPARAM(Self);
  Result := GetOpenFileNameW(OFN);
  if FPreviewPanel.ParentWindow <> 0 then FPreviewPanel.ParentWindow := 0;
  if Result then
  begin
    FileName := UTF8Encode(UnicodeString(PWideChar(@FileBuf[0])));
    FilterIndex := OFN.nFilterIndex;
  end;
  DoClose;
end;

{$ELSE}
procedure TOpenTxtFileDialog.DoShow;
var
  PreviewRect: TRect;
begin
  if FShowPreview then
  begin

  { Set preview area to entire dialog }
  GetClientRect(Handle, PreviewRect);
  { Move preview area to right of static area }
  PreviewRect.Left := GetStaticRect.Right;
  Inc(PreviewRect.Top, 4);
  FPreviewPanel.BoundsRect := PreviewRect;
  FPreviewPanel.ParentWindow := Handle;

  end
  else
  begin
    FPreviewPanel.Visible := False;
  end;

  inherited DoShow;
end;

function TOpenTxtFileDialog.Execute : Boolean;
begin
  if FShowPreview and NewStyleControls and not (ofOldStyleDialog in Options) then
    Template := 'DLGTEMPLATE' else
    Template := nil;
  Result := inherited Execute;
end;
{$ENDIF}

procedure Register;
begin
  RegisterComponents('EPA', [TOpenTxtFileDialog]);
end;

end.
