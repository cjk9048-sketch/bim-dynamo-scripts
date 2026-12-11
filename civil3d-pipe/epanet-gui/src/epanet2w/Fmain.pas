unit Fmain;

{-------------------------------------------------------------------}
{                    Unit:    Fmain.pas                             }
{                    Project: EPANET2W                              }
{                    Version: 2.2                                   }
{                    Date:    6/24/19                               }
{                    Author:  L. Rossman                            }
{                                                                   }
{   Delphi form unit containing main unit for EPANET2W.             }
{                                                                   }
{   EPANET2W is the Windows version of EPANET 2 -- a program that   }
{   simulates the hydraulic and water quality behavior of           }
{   pressurized pipe networks.                                      }
{                                                                   }
{   This unit contains the main MDI parent form, MainForm.          }
{   It handles all user selections from the main menu.              }
{                                                                   }
{   Consult the files Uglobals.pas and Consts.txt for a             }
{   description of global constants, record and class types,        }
{   and global variables.                                           }
{-------------------------------------------------------------------}

interface

uses
  SysUtils, Windows, Messages, Classes, Graphics, Controls, Forms,
  Dialogs, Menus, ExtCtrls, Buttons, StdCtrls, ComCtrls, ExtDlgs,
  ImgList, System.UITypes, ToolWin, Printers, PgSetup, OpenDlg, Xprinter,
  Uglobals, Uutils, LazCompat;

const
  MSG_NO_MAP_FILE = 'Could not read map file ';
  MSG_NO_PUMPS = 'Cannot generate an Energy Report. Network contains no pumps.';
  MSG_NO_CALIB_DATA = 'No calibration data has been registered for this project.';
  MSG_NO_INPUT_FILE = 'Input file no longer exists.';
  MSG_NOT_EPANET_FILE = 'Not an EPANET file.';
  MSG_READONLY = ' is read-only.'#10+
    'Use File >> Save As command to save it under a different name.';
  MSG_NO_BACKDROP = 'Could not find backdrop file ';
  MSG_FIND_BACKDROP = '. Do you want to search for it?';

  TXT_MAIN_CAPTION = 'EPANET 2.2';
  TXT_AUTOLENGTH = 'Auto-Length ';
  TXT_STATUS_REPORT = 'Status Report';
  TXT_SAVE_CHANGES = 'Save changes made to current project?';
  TXT_WARNING = '  WARNING:';
  TXT_TITLE = 'TITLE:';
  TXT_NOTES = 'NOTES:';
  TXT_HIDE = '&Hide';
  TXT_SHOW = '&Show';

  TXT_OPEN_PROJECT_TITLE = 'Open a Project';
  TXT_OPEN_MAP_TITLE = 'Open a Map';
  TXT_OPEN_SCENARIO_TITLE = 'Open a Scenario';
  TXT_OPEN_NETWORK_TITLE = 'Open a Network';
  TXT_SAVE_PROJECT_TITLE = 'Save Project As';
  TXT_SAVE_SCENARIO_TITLE = 'Save Scenario As';
  TXT_SAVE_NETWORK_TITLE = 'Save Network As';

  TXT_OPEN_PROJECT_FILTER =
   'Network files (*.NET)|*.NET|Input file (*.INP)|*.INP|' +
   'Backup files (*.BAK)|*.BAK|All files|*.*';
  TXT_SAVE_PROJECT_FILTER = 'Network files (*.NET)|*.NET|All files|*.*';
  TXT_NETWORK_FILTER = 'Input files (*.INP)|*.INP|All files|*.*';
  TXT_SCENARIO_FILTER = 'Scenario files (*.SCN)|*.SCN|All files|*.*';
  TXT_MAP_FILTER  = 'Map files (*.MAP)|*.MAP|All files|*.*';

type
  TMainForm = class(TForm)
    MainMenu1: TMainMenu;

    MnuFile: TMenuItem;
      MnuNew: TMenuItem;
      MnuOpen: TMenuItem;
      MnuSave: TMenuItem;
      MnuSaveAs: TMenuItem;
      N1: TMenuItem;
      MnuImport: TMenuItem;
        MnuImportMap: TMenuItem;
        MnuImportScenario: TMenuItem;
        MnuImportNetwork: TMenuItem;
      MnuExport: TMenuItem;
        MnuExportMap: TMenuItem;
        MnuExportScenario: TMenuItem;
        MnuExportNetwork: TMenuItem;
      N10: TMenuItem;
      MnuPageSetup: TMenuItem;
      MnuPrintPreview: TMenuItem;
      MnuPrint: TMenuItem;
      N11: TMenuItem;
      MnuPreferences: TMenuItem;
      N2: TMenuItem;
      MRU1: TMenuItem;
      MRU2: TMenuItem;
      MRU3: TMenuItem;
      MRU4: TMenuItem;
      MRUSep: TMenuItem;
      MnuExit: TMenuItem;

    MnuEdit: TMenuItem;
      MnuCopy: TMenuItem;
      N3: TMenuItem;
      MnuSelectObject: TMenuItem;
      MnuSelectVertex: TMenuItem;
      MnuSelectRegion: TMenuItem;
      MnuSelectAll: TMenuItem;
      N16: TMenuItem;
      MnuGroupEdit: TMenuItem;

    MnuView: TMenuItem;
      MnuDimensions: TMenuItem;
      MnuBackdrop: TMenuItem;
        MnuBackdropLoad: TMenuItem;
        MnuBackdropUnload: TMenuItem;
        MnuBackdropAlign: TMenuItem;
        N15: TMenuItem;
        MnuBackdropShow: TMenuItem;
      N5: TMenuItem;
      MnuPan: TMenuItem;
      MnuZoomIn: TMenuItem;
      MnuZoomOut: TMenuItem;
      MnuFullExtent: TMenuItem;
      N14: TMenuItem;
      MnuFind: TMenuItem;
      MnuQuery: TMenuItem;
      N12: TMenuItem;
      MnuOVMap: TMenuItem;
      MnuLegends: TMenuItem;
        MnuNodeLegend: TMenuItem;
        MnuLinkLegend: TMenuItem;
        MnuTimeLegend: TMenuItem;
        N6: TMenuItem;
        MnuModifyLegend: TMenuItem;
          MnuModifyNodeLegend: TMenuItem;
          MnuModifyLinkLegend: TMenuItem;
      MnuToolbars: TMenuItem;
        MnuStdToolbar: TMenuItem;
        MnuMapToolbar: TMenuItem;
      N7: TMenuItem;
      MnuViewOptions: TMenuItem;

    MnuProject: TMenuItem;
      MnuProjectDefaults: TMenuItem;
      MnuProjectDescription: TMenuItem;
      MnuProjectCalibData: TMenuItem;
      N9: TMenuItem;
      MnuAnalysisOptions: TMenuItem;
      MnuProjectRunAnalysis: TMenuItem;

    MnuReport: TMenuItem;
      MnuReportStatus: TMenuItem;
      MnuReportEnergy: TMenuItem;
      MnuReportCalibration: TMenuItem;
      MnuReportReaction: TMenuItem;
      MnuReportFull: TMenuItem;
      N13: TMenuItem;
      MnuGraph: TMenuItem;
      MnuTable: TMenuItem;
      N8: TMenuItem;
      MnuReportOptions: TMenuItem;

    MnuWindow: TMenuItem;
      MnuArrange: TMenuItem;
      MnuCloseAll: TMenuItem;

    MnuHelp: TMenuItem;
      MnuHelpTopics: TMenuItem;
      MnuHelpUnits: TMenuItem;
      MnuHelpTutorial: TMenuItem;
      N4: TMenuItem;
      MnuAbout: TMenuItem;

    PopupMenu1: TPopupMenu;
      PopupAutoLength: TMenuItem;

    OpenTextFileDialog: TOpenTxtFileDialog;
    OpenPictureDialog: TOpenPictureDialog;
    SaveDialog: TSaveDialog;
    FontDialog: TFontDialog;
    ImageList: TImageList;

    ProgressPanel: TPanel;
      ProgressBar: TProgressBar;
    StatusPanel: TPanel;
      StatusBarPanel1: TPanel;
      StatusBarPanel2: TPanel;
      StatusBarPanel3: TPanel;
      StatusBarPanel4: TPanel;
      StatusBarPanel5: TPanel;
      RunStatusBox: TPaintBox;
    thePrinter: TPrintControl;
    ControlBar1: TControlBar;
    StdToolBar: TToolBar;
    MapToolBar: TToolBar;
    TBNew: TToolButton;
    TBOpen: TToolButton;
    TBSave: TToolButton;
    TBPrint: TToolButton;
    TBSep1: TToolButton;
    TBCopy: TToolButton;
    TBDelete: TToolButton;
    TBFind: TToolButton;
    TBSep2: TToolButton;
    TBRun: TToolButton;
    TBSep3: TToolButton;
    TBQuery: TToolButton;
    TBGraph: TToolButton;
    TBTable: TToolButton;
    TBOptions: TToolButton;
    ImageList1: TImageList;
    ToolButton1: TToolButton;
    ToolButton14: TToolButton;
    ImageList2: TImageList;
    ToolButton2: TToolButton;
    ToolButton3: TToolButton;
    ToolButton4: TToolButton;
    ToolButton5: TToolButton;
    ToolButton13: TToolButton;
    TBSep4: TToolButton;
    ToolButton6: TToolButton;
    ToolButton7: TToolButton;
    ToolButton8: TToolButton;
    ToolButton9: TToolButton;
    ToolButton10: TToolButton;
    ToolButton11: TToolButton;
    ToolButton12: TToolButton;
    PageSetupDialog: TPageSetupDialogEx;

    procedure FormCreate(Sender: TObject);
    procedure FormClose(Sender: TObject; var Action: TCloseAction);
    procedure FormCloseQuery(Sender: TObject; var CanClose: Boolean);

    procedure MnuFileClick(Sender: TObject);
    procedure MnuNewClick(Sender: TObject);
    procedure MnuOpenClick(Sender: TObject);
    procedure MnuSaveClick(Sender: TObject);
    procedure MnuSaveAsClick(Sender: TObject);
    procedure MnuImportMapClick(Sender: TObject);
    procedure MnuImportScenarioClick(Sender: TObject);
    procedure MnuImportNetworkClick(Sender: TObject);
    procedure MnuExportMapClick(Sender: TObject);
    procedure MnuExportScenarioClick(Sender: TObject);
    procedure MnuExportNetworkClick(Sender: TObject);
    procedure MnuPageSetupClick(Sender: TObject);
    procedure MnuPrintPreviewClick(Sender: TObject);
    procedure MnuPrintClick(Sender: TObject);
    procedure MnuPreferencesClick(Sender: TObject);
    procedure MRUClick(Sender: TObject);
    procedure MnuExitClick(Sender: TObject);

    procedure MnuEditClick(Sender: TObject);
    procedure MnuCopyClick(Sender: TObject);
    procedure MnuSelectObjectClick(Sender: TObject);
    procedure MnuSelectVertexClick(Sender: TObject);
    procedure MnuSelectRegionClick(Sender: TObject);
    procedure MnuSelectAllClick(Sender: TObject);
    procedure MnuGroupEditClick(Sender: TObject);

    procedure MapActionClick(Sender: TObject);
    procedure MnuBackdropClick(Sender: TObject);
    procedure MnuBackdropLoadClick(Sender: TObject);
    procedure MnuBackdropShowClick(Sender: TObject);
    procedure MnuDimensionsClick(Sender: TObject);
    procedure MnuBackdropUnloadClick(Sender: TObject);
    procedure MnuBackdropAlignClick(Sender: TObject);
    procedure MnuFindClick(Sender: TObject);
    procedure MnuQueryClick(Sender: TObject);
    procedure MnuOVMapClick(Sender: TObject);
    procedure MnuLegendsClick(Sender: TObject);
    procedure MnuNodeLegendClick(Sender: TObject);
    procedure MnuLinkLegendClick(Sender: TObject);
    procedure MnuTimeLegendClick(Sender: TObject);
    procedure MnuModifyLegendClick(Sender: TObject);
    procedure MnuModifyLinkLegendClick(Sender: TObject);
    procedure MnuModifyNodeLegendClick(Sender: TObject);
    procedure MnuStdToolbarClick(Sender: TObject);
    procedure MnuMapToolbarClick(Sender: TObject);
    procedure MnuViewOptionsClick(Sender: TObject);

    procedure MnuProjectDefaultsClick(Sender: TObject);
    procedure MnuProjectSummaryClick(Sender: TObject);
    procedure MnuProjectCalibDataClick(Sender: TObject);
    procedure MnuAnalysisOptionsClick(Sender: TObject);
    procedure MnuProjectRunAnalysisClick(Sender: TObject);

    procedure MnuReportClick(Sender: TObject);
    procedure MnuReportStatusClick(Sender: TObject);
    procedure MnuReportEnergyClick(Sender: TObject);
    procedure MnuReportCalibrationClick(Sender: TObject);
    procedure MnuReportReactionClick(Sender: TObject);
    procedure MnuReportFullClick(Sender: TObject);
    procedure MnuGraphClick(Sender: TObject);
    procedure MnuTableClick(Sender: TObject);
    procedure MnuReportOptionsClick(Sender: TObject);

    procedure MnuWindowClick(Sender: TObject);
    procedure MnuArrangeClick(Sender: TObject);
    procedure MnuCloseAllClick(Sender: TObject);
    procedure MnuHelpTopicsClick(Sender: TObject);
    procedure MnuHelpUnitsClick(Sender: TObject);
    procedure MnuHelpTutorialClick(Sender: TObject);
    procedure MnuAboutClick(Sender: TObject);
    procedure PopupMenu1Popup(Sender: TObject);
    procedure PopupAutoLengthClick(Sender: TObject);

    procedure ToolButton1Click(Sender: TObject);
    procedure ToolButton13Click(Sender: TObject);
    procedure TBDeleteClick(Sender: TObject);
    procedure StdToolBarClose(Sender: TObject);
    procedure MapToolBarClose(Sender: TObject);
    procedure RunStatusBoxPaint(Sender: TObject);
    procedure OpenTextFileDialogPreview(Sender: TObject; Fname: String;
      var S: String; var WW: Boolean);
    procedure TBOptionsClick(Sender: TObject);
    procedure FormShow(Sender: TObject);
  private
    { Private declarations }
    procedure ClearAll;
    procedure CloseForms;
    procedure CreateTempFiles;
    procedure DeleteTempFiles;
    procedure FindBackdropFile;
    procedure InitPageLayout;
    procedure MRUDisplay(Sender: TObject);
    procedure MRUUpdate(Sender: TObject; const AddFileName: String);
    procedure OpenFile(Sender: TObject; const Fname: String);
    procedure Print(Dest: TDestination);
    procedure RefreshForms;
    procedure RunSimulation;
    procedure SaveFile(Fname: String);
    function  SaveFileDlg(Sender: TObject): Integer;
    procedure ShowAutoLengthStatus;
    procedure ShowRunStatus;
    {$IFDEF FPC}
  private
    // VCL's TForm.WindowMenu: list of MDI child windows in the Window menu
    WindowListForms: array of TCustomForm;
    procedure RefreshWindowList;
    procedure WindowListClick(Sender: TObject);
    {$ENDIF}
  private
    // DH link (see DhLink.pas)
    DhReloading: Boolean;
    procedure DhHello(Data: PtrInt);
    procedure DhSelect(IsLink: Boolean; const ID: String);
    procedure DhShowOnMap(ObjType, Index: Integer);
    procedure DhReload(const Fname: String);
    procedure DhRun;
    procedure DhExport(const Fname: String);
    function  DhHoldBlocked: Boolean;
    procedure DhTime(const Arg: String);
    procedure DhKeyDown(Sender: TObject; var Key: Word; Shift: TShiftState);
 public
    { Public declarations }
    MRUList:  TStringList;
    procedure DhCommand(const Cmd: String);
    procedure CreateGraph(GraphSelection: TGraphSelection);
    function  FormExists(const Name: String): Boolean;
    procedure HideProgressBar;
    procedure PageSetup;
    procedure PanButtonClick;
    procedure RefreshMapForm;
    procedure SelectorButtonClick;
    procedure SetChangeFlags;
    procedure ShowProgressBar(const Msg: String);
    procedure UpdateProgressBar(var Count: Integer; const StepSize: Integer);
end;

var
  MainForm: TMainForm;

implementation

{$R *.lfm}
{$R mycurs32.res}  // Resource file containing custom cursors

uses
  DhLink, DhEdit,
  Fbrowser, Fcalib, Fcontour, Fenergy, Fgraph, Fmap, Fovmap, Fproped,
  Fsimul, Fstatus, Fsummary, Ftable, Dabout, Dcalib1, Dcalib2, Ddefault,
  Ddataexp, Dfind, Dgraph, Dgrouped, Dmapexp, Dprefers, Dquery,
  Dtable, Uexport, Ufileio, Uimport, Uinifile, Uinput, Uoutput, Ureport;


//===================================================================
//            Form Creation, Resizing, & Closing Handlers
//===================================================================


procedure TMainForm.FormCreate(Sender: TObject);
//----------------------------------------------
// Main form's OnCreate event handler.
//----------------------------------------------
var
  i  : Integer;
begin

// Load custom cursors
  Screen.Cursors[crXHAIR]   := LoadCursor(HInstance, PChar('xhair'));
  Screen.Cursors[crZOOMIN]  := LoadCursor(HInstance, PChar('zoomin'));
  Screen.Cursors[crZOOMOUT] := LoadCursor(HInstance, PChar('zoomout'));
  Screen.Cursors[crFIST]    := LoadCursor(HInstance, PChar('fist'));
  Screen.Cursors[crMOVE]    := LoadCursor(HInstance, PChar('move'));
  Screen.Cursors[crPENCIL]  := LoadCursor(HInstance, PChar('pencil'));
  Screen.Cursors[crARROWTIP]:= LoadCursor(HInstance, PChar('arrowtip'));

// Assign various directories
  EpanetDir := ExtractFilePath(Application.ExeName);
  WindowsDir := Uutils.GetWindowsDir;
  IniFileDir := Uutils.GetAppDataDir('EPANET', EpanetDir);
  RenameFile(EpanetDir+INIFILE, IniFileDir+INIFILE);

  Application.HelpFile := EpanetDir + HLPFILE;
  {$IFDEF FPC}
  TempDir := Uutils.GetTempFolder;
  {$ELSE}
  TempDir := System.IOUtils.TPath.GetTempPath;
  {$ENDIF}
  if TempDir = '' then TempDir := EpanetDir;

// Use '.' as decimal separator
// (DecimalSeparator is a built-in Delphi global variable)
  Application.UpdateFormatSettings := false;
  FormatSettings.DecimalSeparator := '.';

// Create most-recently-used file lists
  MRUList := TStringList.Create;

// Create calibration data lists
  for i := Low(NodeCalibData) to High(NodeCalibData) do
    NodeCalibData[i].Locations := TStringList.Create;
  for i := Low(LinkCalibData) to High(LinkCalibData) do
    LinkCalibData[i].Locations := TStringList.Create;

// Use default dimensions and backdrop for network map
  MapDimensions := DefMapDimensions;
  MapBackdrop := DefMapBackdrop;

// Use default number of decimal places
  for i := 0 to NODEVIEWS do NodeUnits[i].Digits := 2;
  for i := 0 to LINKVIEWS do LinkUnits[i].Digits := 2;
  LinkUnits[LINKLENGTH].Digits := 0;
  LinkUnits[FRICTION].Digits := 3;
  QueryColor := clRed;

// Create Network database object
  Network := TNetwork.Create;
  CurrentItem[CNTRLS] := 0;
  CurrentItem[OPTS] := 0;

// Disable printing options if there are no printers
  thePrinter.SetShowProgress(True);
  if Printer.Printers.Count = 0 then
  begin
    MnuPageSetup.Enabled := False;
    MnuPrintPreview.Enabled := False;
    MnuPrint.Enabled := False;
    TBPrint.Enabled := False;
  end;

// Set status flags
  RunStatus := rsNone;
  RunFlag := False;
  QueryFlag := False;
  HasChanged := False;
  ToolButton1.Down := True;

// Create Property Editor form
  PropEditForm := TPropEditForm.Create(self);

// Retrieve preferences from .INI file
// (Must have created PropEditForm first)
  Uinifile.ReadMainFormSize;
  Uinifile.ReadIniFile;
  Uinifile.ReadDefaults;

{$IFDEF FPC}
// Lazarus port: gray disabled toolbar buttons as the Windows toolbar does
  StdToolBar.DisabledImages := LazCompat.MakeDisabledImages(ImageList1, Self);
  MapToolBar.DisabledImages := LazCompat.MakeDisabledImages(ImageList2, Self);
{$ENDIF}

// Initialize checked status of view menu toolbar options
  MnuStdToolbar.Checked := StdToolBar.Visible;
  MnuMapToolbar.Checked := MapToolbar.Visible;

// Display status panel, hide progress meter panel
  ProgressPanel.Visible := False;
  StatusPanel.Visible := True;

// Set font style
  Uglobals.SetFont(self);
  Uglobals.SetFont(PropEditForm);

// Prevent form from repainting itself for now
  LockWindowUpdate(Handle);

// Enable only for testing
  //ReportMemoryLeaksOnShutdown := True;
end;


procedure TMainForm.FormShow(Sender: TObject);
//-----------------------------------------------------
// Main form's OnShow handler.
// Creates Browser and Map forms
//-----------------------------------------------------
begin
  if Assigned(BrowserForm) and Assigned(MapForm) then exit;
  {$IFDEF FPC}
  // Lazarus port: LCL's TControlBar puts the Standard toolbar on a second
  // row when it first lays out its bands; keep both toolbars on one row
  // as the original does (this also fixes the height used for the map).
  StdToolBar.Top := MapToolBar.Top;
  {$ENDIF}
  BrowserForm := TBrowserForm.Create(self);
  MapForm := TMapForm.Create(self);
  MapForm.SetPanelPos;
  MapForm.RedrawOnResize := True;

  // Allow form to repaint itself
  LockWindowUpdate(0);

  // DH link: started by the DH pipe add-in with /dhlink=<window>.
  // HELLO goes out once the window is up; selections made while the
  // file is being opened are not reported.
  if DhLink.DhActive then
  begin
    DhLink.DhMapBusy := MapForm.DhBusy;
    DhLink.DhStart(Handle, DhCommand);
    DhLink.DhBeginQuiet;
    Application.QueueAsyncCall(DhHello, 0);
    // ★[JACK 1205 Esc] 초점이 어느 창에 있어도 Esc 를 먼저 봄(DhKeyDown)
    Application.AddOnKeyDownBeforeHandler(DhKeyDown);
  end;

  // Open file if one provided on command line,
  // otherwise simulate a click on File|New
  // (DH link: the first argument that is not /dhlink=; without /dhlink
  //  this is ParamStr(1) as before)
  if DhLink.DhFileParam <> '' then OpenFile(Sender, DhLink.DhFileParam)
  else MnuNewClick(Sender);
end;


procedure TMainForm.FormClose(Sender: TObject; var Action: TCloseAction);
//-----------------------------------------------------------------------
// Main form's OnClose handler; Frees all allocated resources.
//-----------------------------------------------------------------------
var
  i: Integer;
begin
// DH link: tell the add-in that EPANET is closing (no command is run after BYE)
  DhLink.DhBye;
  if DhLink.DhActive then Application.RemoveOnKeyDownBeforeHandler(DhKeyDown);

// Save preferences to .INI file
  Uinifile.SaveIniFile;
  Uinifile.SaveMainFormSize;

// Clear any current output results
  CloseForms;
  Uoutput.ClearOutput;
  DeleteTempFiles;

// Free memory allocated for network database
  Network.Clear;
  Network.Free;

// Free MRU & calibration data string lists
  MRUList.Free;
  for i := Low(NodeCalibData) to High(NodeCalibData) do
    NodeCalibData[i].Locations.Free;
  for i := Low(LinkCalibData) to High(LinkCalibData) do
    LinkCalibData[i].Locations.Free;
end;


procedure TMainForm.FormCloseQuery(Sender: TObject; var CanClose: Boolean);
//------------------------------------------------
// OnCloseQuery handler for Main form.
// Checks if user wants to save input file
// or cancel the close request.
//------------------------------------------------
begin
  // ★[DH 0.71b 3차 G1] EXPORT 가 바꿔 넣기를 기다리는 중이면 닫기를 끝난 뒤로 미룸(WM_CLOSE
  // 훅과 같은 뜻 — File › Exit 는 Close 를 바로 불러 훅을 안 거침 · 전: 기다리는 중에 망을
  // 풀어 EXPORTFAIL Access violation · 고친 값이 캐드로 못 감 · 검토 exp14).
  if DhLink.DhHoldClose then
  begin
    CanClose := False;
    Exit;
  end;
  if SaveFileDlg(Sender) = mrCancel then
    CanClose := False
  else
    CanClose := True;
end;


//===================================================================
//                        File Menu Handlers
//===================================================================

procedure TMainForm.MnuFileClick(Sender: TObject);
//-------------------------------------------------
// OnClick handler for File menu
//-------------------------------------------------
begin
// Enable/disable printing (if printing is allowed)
  if MnuPageSetup.Enabled then
  begin
    MnuPrint.Enabled :=
      (ActiveMDIChild is TStatusForm) or
      (ActiveMDIChild is TEnergyForm) or
      (ActiveMDIChild is TCalibReportForm) or
      (ActiveMDIChild is TTableForm) or
      (ActiveMDIChild is TGraphForm) or
      (ActiveMDIChild is TContourForm) or
      (ActiveMDIChild is TMapForm);
    MnuPrintPreview.Enabled := MnuPrint.Enabled;
  end;

// Display menu items for most recently used files
  MRUDisplay(Sender);
end;


procedure TMainForm.MnuNewClick(Sender: TObject);
//-------------------------------------------------------------
// Creates a new project when File|New selected from main menu.
//-------------------------------------------------------------
begin
  if DhHoldBlocked then Exit;   // ★[DH 0.71b 3차 G1]
// Save current input data if it has changed
  if SaveFileDlg(Sender) = mrCancel then Exit;

// Close any output display forms
  CloseForms;

// Re-set name of input data file
  InputFileName := '';
  InputFileType := iftNET;
  Caption := TXT_MAIN_CAPTION;
  ReadOnlyFlag := False;

// Clear previous network database
  ClearAll;
  ShowRunStatus;
  PageSetup;

// Make Junctions the current object in Browser
  CurrentList := -1;
  BrowserForm.UpdateBrowser(JUNCS,-1);
end;


procedure TMainForm.MnuOpenClick(Sender: TObject);
//------------------------------------------------------------------
// Opens existing project file when File|Open selected from main menu.
//------------------------------------------------------------------
begin
  if DhHoldBlocked then Exit;   // ★[DH 0.71b 3차 G1]
// Prompt user to save current network data or cancel
  if SaveFileDlg(Sender) = mrCancel then Exit;

// Execute open file dialog
  with OpenTextFileDialog do
  begin
  // Set options for Open File Dialog control
    Title := TXT_OPEN_PROJECT_TITLE;
    Filter := TXT_OPEN_PROJECT_FILTER;
    if InputFileType = iftINP then FilterIndex := 2
    else FilterIndex := 1;
    Filename := ExtractFileName(InputFileName);
    Options := Options - [ofHideReadOnly];
    if Execute then
    begin
      ReadOnlyFlag := (ofReadOnly in Options) or
                      (HasAttr(FileName, faReadOnly));
      OpenFile(Sender,Filename);
    end;
    FilterIndex := 1;
  end;
end;


procedure TMainForm.MnuSaveClick(Sender: TObject);
//------------------------------------------------
// OnClick handler for File|Save menu item.
//------------------------------------------------
begin
// Implement SaveAs for new, un-named project or for .INP input file
  if (Length(InputFileName) = 0)
  or (InputFileType = iftINP)
  then MnuSaveAsClick(Sender)

// Otherwise save project under current file name
  else SaveFile(InputFileName);
end;


procedure TMainForm.MnuSaveAsClick(Sender: TObject);
//---------------------------------------------------------------------
// Saves project to new file when File|Save As selected from main menu.
//---------------------------------------------------------------------
begin
  with SaveDialog do
  begin
    Title := TXT_SAVE_PROJECT_TITLE;
    Filter := TXT_SAVE_PROJECT_FILTER;
    DefaultExt := 'net';
    if Length(InputFileName) > 0 then Filename :=
      ChangeFileExt(ExtractFileName(InputFileName),'.net')
    else Filename := '*.net';
    if Execute then SaveFile(Filename);
    DefaultExt := '';
  end;
end;


procedure TMainForm.MnuImportScenarioClick(Sender: TObject);
//-----------------------------------------------------------------
// Imports previously saved data when File|Import|Scenario selected
//-----------------------------------------------------------------
begin
  if DhHoldBlocked then Exit;   // ★[DH 0.71b 3차 G1]
  with OpenTextFileDialog do
  begin
    Title := TXT_OPEN_SCENARIO_TITLE;
    Filter := TXT_SCENARIO_FILTER;
    Filename := '*.scn';
    Options := Options + [ofHideReadOnly];
    if Execute then Uimport.ReadScnFile(Filename);
  end;
end;


procedure TMainForm.MnuImportMapClick(Sender: TObject);
//----------------------------------------------------------
// Imports network map when File|Import|Map selected
//----------------------------------------------------------
begin
  if DhHoldBlocked then Exit;   // ★[DH 0.71b 3차 G1]
  with OpenTextFileDialog do
  begin

  // Set options & execute Open File dialog
    Title := TXT_OPEN_MAP_TITLE;
    Filter := TXT_MAP_FILTER;
    Filename := '*.map';
    Options := Options + [ofHideReadOnly];
    if Execute then
    begin

    // Read new map file & redraw network map
      if (Uimport.ImportMapFile(Filename)) then
      begin
        FindBackdropFile;
        MapForm.Map.Rescale(MapDimensions);
        MapForm.OpenMapBackdrop;
        MapForm.RedrawMap;
        OVMapForm.Rescale;
      end
      else Uutils.MsgDlg(Msg_NO_MAP_FILE + Filename, mtError, [mbOK]);
    end;
  end;
end;


procedure TMainForm.MnuImportNetworkClick(Sender: TObject);
//---------------------------------------------------------
// Imports new network from file saved in ASCII text format
// when File|Import|Network selected.
//---------------------------------------------------------
begin
  if DhHoldBlocked then Exit;   // ★[DH 0.71b 3차 G1]
// Save current network data if it has changed
  if SaveFileDlg(Sender) = mrCancel then Exit;
  with OpenTextFileDialog do
  begin

  // Set options for Open File Dialog control
    Title := TXT_OPEN_NETWORK_TITLE;
    Filter := TXT_NETWORK_FILTER;
    Filename := '*.inp';
    Options := Options - [ofHideReadOnly];

  // Execute dialog & open input file
    if Execute then
    begin
      ReadOnlyFlag := (ofReadOnly in Options) or
                      (HasAttr(FileName, faReadOnly));
      OpenFile(Sender,Filename);
    end;
  end;
end;


procedure TMainForm.MnuExportScenarioClick(Sender: TObject);
//---------------------------------------------------------
// Displays dialog box allowing user to save selected
// category of network data when File|Export|Scenario selected.
//----------------------------------------------------------
begin
  with TDataExportForm.Create(self) do
  try
    ShowModal;
  finally
    Free;
  end;
end;


procedure TMainForm.MnuExportMapClick(Sender: TObject);
//------------------------------------------------------
// Saves network map to Windows metafile or AutoCad DXF
// file when File|Export|Map selected.
//------------------------------------------------------
begin
  with TMapExportForm.Create(self) do
  try
    ShowModal;
  finally
    Free;
  end;
end;


procedure TMainForm.MnuExportNetworkClick(Sender: TObject);
//--------------------------------------------------------
// Saves network data to ASCII text file when
// File|Export|Network selected.
//--------------------------------------------------------
begin
  with SaveDialog do
  begin
    Title := TXT_SAVE_NETWORK_TITLE;
    Filter := TXT_NETWORK_FILTER;
    if (Length(InputFileName) > 0) then Filename :=
      ChangeFileExt(ExtractFileName(InputFileName),'.inp')
    else Filename := '*.inp';
    if Execute then
    begin
      if ExtractFileExt(Filename) = '' then Filename := Filename + '.inp';
      if (CompareText(InputFileName,Filename) = 0)
      and ReadOnlyFlag
      then Uutils.MsgDlg(ExtractFileName(InputFileName) +
           MSG_READONLY, mtInformation, [mbOK])
      else Uexport.ExportDataBase(Filename,True)
    end;
  end;
end;


procedure TMainForm.MnuPageSetupClick(Sender: TObject);
//----------------------------------------------------------
// Displays Page Setup dialog when File|Page Setup selected
//----------------------------------------------------------
begin
  with PageSetupDialog, PageLayout do
  begin
  // Transfer current margin settings from PageLayout to
  // the PageSetupDialog component
    PageMargins.Left   := LMargin;
    PageMargins.Right  := RMargin;
    PageMargins.Top    := TMargin;
    PageMargins.Bottom := BMargin;
    Printer.Orientation := TPrinterOrientation(Orientation);

  // Execute the dialog
    if PageSetupDialog.Execute then
    begin
    // Transfer new margins to PageLayout
      LMargin := PageMargins.Left;
      RMargin := PageMargins.Right;
      TMargin := PageMargins.Top;
      BMargin := PageMargins.Bottom;

    // Setup the printed page again
      Orientation := Ord(Printer.Orientation);
      PageSetup;
      HasChanged := True;
    end;
  end;
end;


procedure TMainForm.MnuPrintPreviewClick(Sender: TObject);
//----------------------------------------------------------------------
// Prints active window to preview form when File|Print Preview selected
//----------------------------------------------------------------------
begin
  Print(dPreview);
end;


procedure TMainForm.MnuPrintClick(Sender: TObject);
//----------------------------------------------------------------------
// Prints active window to printer form when File|Print selected
//----------------------------------------------------------------------
begin
  Print(dPrinter);
end;


procedure TMainForm.Print(Dest: TDestination);
//-------------------------------------------------------------
// Prints the active window to Dest (Preview window or printer)
//-------------------------------------------------------------
begin
    if ActiveMDIChild is TMapForm then
      TMapForm(ActiveMDIChild).Print(Dest)
    else if ActiveMDIChild is TGraphForm then
      TGraphForm(ActiveMDIChild).Print(Dest)
    else if ActiveMDIChild is TTableForm then
      TTableForm(ActiveMDIChild).Print(Dest)
    else if ActiveMDIChild is TStatusForm then
      TStatusForm(ActiveMDIChild).Print(Dest)
    else if ActiveMDIChild is TContourForm then
      TContourForm(ActiveMDIChild).Print(Dest)
    else if ActiveMDIChild is TCalibReportForm then
      TCalibReportForm(ActiveMDIChild).Print(Dest)
    else if ActiveMDIChild is TEnergyForm then
      TEnergyForm(ActiveMDIChild).Print(Dest);
end;


procedure TMainForm.MnuPreferencesClick(Sender: TObject);
//----------------------------------------------------------------
// Displays Preferences dialog box when File|Preferences selected
//----------------------------------------------------------------
begin
  with TPreferencesForm.Create(self) do
  try
    if ShowModal = mrOK then MapForm.RedrawMap;
  finally
    Free;
  end;
end;


procedure TMainForm.MnuExitClick(Sender: TObject);
//-----------------------------------------------------------
// Shuts down program when File|Exit selected from main menu.
//-----------------------------------------------------------
begin
  Close;
end;


//===================================================================
//                         Edit Menu Handlers
//===================================================================

procedure TMainForm.MnuEditClick(Sender: TObject);
//----------------------------------------------------
// OnClick handler for Edit menu
//----------------------------------------------------
begin
// Group editing applies only if fenceline drawn on map
  MnuGroupEdit.Enabled := (Not MapForm.Linking) and
                          (MapForm.NumFencePts > 0);

// Can only copy graph, table, or report forms
  MnuCopy.Enabled := (ActiveMDIChild is TMapForm) or
                     (ActiveMDIChild is TGraphForm) or
                     (ActiveMDIChild is TTableForm) or
                     (ActiveMDIChild is TContourForm) or
                     (ActiveMDIChild is TStatusForm) or
                     (ActiveMDIChild is TCalibReportForm) or
                     (ActiveMDIChild is TEnergyForm);
end;


procedure TMainForm.MnuCopyClick(Sender: TObject);
//-------------------------------------------------------------
// Copies active window to clipboard when Edit|Copy To selected
//-------------------------------------------------------------
begin
  if ActiveMDIChild is TMapForm then
    TMapForm(ActiveMDIChild).CopyTo
  else if ActiveMDIChild is TGraphForm then
    TGraphForm(ActiveMDIChild).CopyTo
  else if ActiveMDIChild is TTableForm then
    TTableForm(ActiveMDIChild).CopyTo
  else if ActiveMDIChild is TContourForm then
    TContourForm(ActiveMDIChild).CopyTo
  else if ActiveMDIChild is TStatusForm then
    TStatusForm(ActiveMDIChild).CopyTo
  else if ActiveMDIChild is TCalibReportForm then
    TCalibReportForm(ActiveMDIChild).CopyTo
  else if ActiveMDIChild is TEnergyForm then
    TEnergyForm(ActiveMDIChild).CopyTo;
end;


procedure TMainForm.MnuSelectObjectClick(Sender: TObject);
//---------------------------------------------------------------------
// Puts map into Object Selection mode when Edit|Select Object selected
//---------------------------------------------------------------------
begin
  SelectorButtonClick;
end;


procedure TMainForm.MnuSelectVertexClick(Sender: TObject);
//---------------------------------------------------------------------
// Puts map into Vertex Selection mode when Edit|Select Vertex selected
//---------------------------------------------------------------------
begin
  ToolButton1Click(ToolButton14);
end;


procedure TMainForm.MnuSelectRegionClick(Sender: TObject);
//---------------------------------------------------------------------
// Puts map into Region Selection mode when Edit|Select Region selected
//---------------------------------------------------------------------
begin
  ToolButton1Click(ToolButton2);
end;


procedure TMainForm.MnuSelectAllClick(Sender: TObject);
//-----------------------------------------------------------------------
// Draws selection region around entire map when Edit|Select All selected
//-----------------------------------------------------------------------
begin
  MapForm.SelectAll;
end;


procedure TMainForm.MnuGroupEditClick(Sender: TObject);
//-----------------------------------------------------------
// Displays a Group Edit dialog when Edit|Group Edit selected
//-----------------------------------------------------------
var
  ObjType     : Integer;  //Type of object to be edited
  PropIndex   : Integer;  //Property to be edited
  ActionType  : Integer;  //Type of editing action
  Value       : String;   //Value for updating selected objects
  Filter      : TFilter;  //Filter on objects selected for editing
begin
  with TGroupEditForm.Create(self) do
  try
    if (ShowModal = mrOK) then
    begin
      GetGroupEditParams(ObjType,PropIndex,ActionType,Value,Filter);
      Uinput.GroupEdit(ObjType,PropIndex,ActionType,Value,Filter);
    end;
  finally
    Free;
  end;
end;


//===================================================================
//                         View Menu Handlers
//===================================================================

procedure TMainForm.MnuDimensionsClick(Sender: TObject);
//------------------------------------------------------
// OnClick handler for View|Dimensions menu item.
//------------------------------------------------------
begin
  MapForm.ModifyMapDimensions;
end;


procedure TMainForm.MnuBackdropClick(Sender: TObject);
//---------------------------------------------------
// OnClick handler for View|Backdrop menu item.
//---------------------------------------------------
var
  EnableFlag: Boolean;
begin
  if MapBackdrop.Visible then MnuBackdropShow.Caption := TXT_HIDE
  else MnuBackdropShow.Caption := TXT_SHOW;
  EnableFlag := (Length(MapBackdrop.Filename) > 0);
  MnuBackdropUnload.Enabled := EnableFlag;
  MnuBackdropAlign.Enabled := EnableFlag;
  MnuBackdropShow.Enabled := EnableFlag;
  MapForm.PopupBackdrop.Checked := MapBackdrop.Visible;
end;


procedure TMainForm.MnuBackdropLoadClick(Sender: TObject);
//--------------------------------------------------------
// Loads backdrop image into map display
//--------------------------------------------------------
begin
  with OpenPictureDialog do
    if Execute then
    begin
      MapBackdrop.Filename := Filename;
      MapBackdrop.Offset.X := 0.00;
      MapBackdrop.Offset.Y := 0.00;
      MapBackdrop.Visible := True;
      MapForm.OpenMapBackdrop;
      MapForm.RedrawMap;
      if OVmapForm.Visible then OVmapForm.Redraw;
      HasChanged := True;
    end;
end;


procedure TMainForm.MnuBackdropUnloadClick(Sender: TObject);
//--------------------------------------------------------
// OnClick handler for View|Backdrop|Unload menu item.
//--------------------------------------------------------
begin
  MapBackdrop := DefMapBackdrop;
  MapForm.RedrawMap;
  OVmapForm.Redraw;
  HasChanged := True;
end;


procedure TMainForm.MnuBackdropAlignClick(Sender: TObject);
//--------------------------------------------------------
// OnClick handler for View|Backdrop|Align menu item.
//--------------------------------------------------------
begin
  MapForm.BeginAligning(Sender);
end;


procedure TMainForm.MnuBackdropShowClick(Sender: TObject);
//--------------------------------------------------------
// OnClick handler for View|Backdrop|Show menu item.
//--------------------------------------------------------
begin
  MapForm.PopupBackdropClick(Sender);
end;


procedure TMainForm.MapActionClick(Sender: TObject);
//--------------------------------------------------
// OnClick handler for Map menu items Full Extent,
// Rescale, Pan, and Zoom.
//--------------------------------------------------
begin
  with MapForm do
  begin
  // Restore the map display
    Show;
    SetFocus;
    WindowState := wsNormal;

  // The Tag property of the menu item was set to a
  // constant corresponding to the action it controls.
    if Sender is TMenuItem then with TMenuItem(Sender) do
    case Tag of

    // Display map at full extent
      FULLEXTENT:
      begin
        FormResize(Sender);
        OVMapForm.ShowMapExtent;
        SelectorButtonClick;
      end;

    // Panning & zooming handled by ToolButtons 3-5
      PAN:     ToolButton1Click(ToolButton3);
      ZOOMIN:  ToolButton1Click(ToolButton4);
      ZOOMOUT: ToolButton1Click(ToolButton5);
    end;
  end;
end;


procedure TMainForm.MnuViewOptionsClick(Sender: TObject);
//-------------------------------------------------------
// Displays Map Options dialog when View|Options selected
//-------------------------------------------------------
begin
  MapForm.SetMapOptions;
end;


procedure TMainForm.MnuFindClick(Sender: TObject);
//----------------------------------------------------
// Activates the Find dialog to locate an object on
// the map when View|Find selected
//-----------------------------------------------------
begin
  FindForm.Visible := True;
end;


procedure TMainForm.MnuQueryClick(Sender: TObject);
//--------------------------------------------------
// Activates the Query dialog to highlight items
// on the map that meet a specific criteria when
// View|Query is selected.
//--------------------------------------------------
begin
  QueryForm.Visible := True;
end;


procedure TMainForm.MnuOVMapClick(Sender: TObject);
//------------------------------------------------
// Toggles display of the Overview Map when
// View|Overview Map selected.
//------------------------------------------------
begin
  MnuOVMap.Checked := not MnuOVMap.Checked;
  OVMapForm.Visible := MnuOVMap.Checked;
end;


procedure TMainForm.MnuLegendsClick(Sender: TObject);
//----------------------------------------------------------
// Enables/disables submenu items when View|Legends selected
//----------------------------------------------------------
begin
// Legend items disabled if no view variable or map is in Query mode
  MnuNodeLegend.Enabled := (not QueryFlag) and (CurrentNodeVar <> NOVIEW);
  MnuLinkLegend.Enabled := (not QueryFlag) and (CurrentLinkVar <> NOVIEW);
  MnuTimeLegend.Enabled := RunFlag;
  MnuModifyLegend.Enabled := (not QueryFlag);  {*** Updated 8/11/00 ***}
end;


procedure TMainForm.MnuLinkLegendClick(Sender: TObject);
//------------------------------------------------------
// Toggles display of Map's Link legend when
// View|Legends|Link selected
//------------------------------------------------------
begin
  MapForm.ToggleLinkLegend;
end;


procedure TMainForm.MnuNodeLegendClick(Sender: TObject);
//------------------------------------------------------
// Toggles display of Map's Node legend when
// View|Legends|Node selected
//------------------------------------------------------
begin
  MapForm.ToggleNodeLegend;
end;


procedure TMainForm.MnuTimeLegendClick(Sender: TObject);
//-----------------------------------------------------
// Toggles display of Map's Time legend when
// View|Legends|Time selected
//-----------------------------------------------------
begin
  MapForm.ToggleTimeLegend;
end;


procedure TMainForm.MnuModifyLegendClick(Sender: TObject);
//-----------------------------------------------------
// Enables/disables submenu items when
// View|Legends|Modify selected
//-----------------------------------------------------
begin
  MnuModifyNodeLegend.Enabled := (CurrentNodeVar <> NOVIEW);
  MnuModifyLinkLegend.Enabled := (CurrentLinkVar <> NOVIEW);
end;


procedure TMainForm.MnuModifyNodeLegendClick(Sender: TObject);
//------------------------------------------------------------
// Displays Legend Editor form when View|Legends|Modify|Node
// is selected.
//------------------------------------------------------------
begin
  MapForm.ModifyNodeLegend;
end;


procedure TMainForm.MnuModifyLinkLegendClick(Sender: TObject);
//------------------------------------------------------------
// Displays Legend Editor form when View|Legends|Modify|Link
// is selected.
//------------------------------------------------------------
begin
  MapForm.ModifyLinkLegend;
end;


procedure TMainForm.MnuStdToolbarClick(Sender: TObject);
//------------------------------------------------------
// Toggles display of Standard Toolbar when
// View|Toolbars|Standard selected
//------------------------------------------------------
begin
  MnuStdToolbar.Checked := not MnuStdToolbar.Checked;
  StdToolBar.Visible := MnuStdToolbar.Checked;
end;


procedure TMainForm.MnuMapToolbarClick(Sender: TObject);
//------------------------------------------------------
// Toggles display of Map Toolabr when
// View|Toolbars|Map selected
//------------------------------------------------------
begin
  MnuMapToolbar.Checked := not MnuMapToolbar.Checked;
  MapToolbar.Visible := MnuMapToolbar.Checked;
end;

procedure TMainForm.StdToolBarClose(Sender: TObject);
//-----------------------------------------------------------
// OnClose handler for Standard Toolbar -
// removes checked status for View|Toolbars|Standard menu item
//-----------------------------------------------------------
begin
  MnuStdToolbar.Checked := False;
end;


procedure TMainForm.MapToolBarClose(Sender: TObject);
//-------------------------------------------------------
// OnClose handler for Map Toolbar -
// removes checked status for View|Toolbars|Map menu item
//-------------------------------------------------------
begin
  MnuMapToolbar.Checked := False;
end;


//===================================================================
//                        Project Menu Handlers
//===================================================================


procedure TMainForm.MnuProjectDefaultsClick(Sender: TObject);
//----------------------------------------------------------------
// Displays Project Defaults dialog when Project|Defaults selected
//----------------------------------------------------------------
begin
  PropEditForm.Hide;
  with TDefaultsForm.Create(self) do
  try
    if (ShowModal = mrOK) and (Modified = True) then
    begin
      SetChangeFlags;
      ShowAutoLengthStatus;
    end;
  finally
    Free;
  end;
end;


procedure TMainForm.MnuProjectSummaryClick(Sender: TObject);
//--------------------------------------------------------------
// Displays Project Summary dialog when Project|Summary selected
//--------------------------------------------------------------
begin
  with TSummaryForm.Create(self) do
  try
    ShowModal;
  finally
    Free;
  end;
end;


procedure TMainForm.MnuProjectCalibDataClick(Sender: TObject);
//--------------------------------------------------------------
// Displays Calibration Data dialog to register calibration data
// when Project|Calibration Data selected
//--------------------------------------------------------------
begin
  with TCalibDataForm.Create(self) do
  try
    if (ShowModal = mrOK) then Ufileio.RegisterCalibData;
  finally
    Free;
  end;
end;


procedure TMainForm.MnuAnalysisOptionsClick(Sender: TObject);
//-----------------------------------------------------------
// Causes Property Editor to display project analysis options
// when Project|Analysis Options is selected
//-----------------------------------------------------------
begin
  BrowserForm.SetOptions;
end;


procedure TMainForm.MnuProjectRunAnalysisClick(Sender: TObject);
//--------------------------------------------------------------
// Analyzes pipe network when Project|Run Analysis is selected
//--------------------------------------------------------------
begin
  RunSimulation;
end;


//===================================================================
//                      Report Menu Handlers
//===================================================================


procedure TMainForm.MnuReportClick(Sender: TObject);
//--------------------------------------------------
// Controls what kind of reports can be generated
// when Report menu is selected
//--------------------------------------------------
var
  ShowFlag: Boolean;
begin
// Reports available only if an analysis run has been made
  ShowFlag := (RunStatus in [rsSuccess, rsError, rsWarning]);
  MnuReportStatus.Enabled := ShowFlag;
  MnuReportEnergy.Enabled := RunFlag;
  MnuReportCalibration.Enabled := RunFlag;
  MnuReportReaction.Enabled := RunFlag and (QualFlag = 1);
  MnuReportFull.Enabled := RunFlag and not UpdateFlag;

// Options menu item is enabled depending on type of active window
  MnuReportOptions.Enabled :=
    (ActiveMDIChild is TCalibReportForm) or
    (ActiveMDIChild is TTableForm) or
    (ActiveMDIChild is TGraphForm) or
    (ActiveMDIChild is TContourForm);
end;


procedure TMainForm.MnuReportStatusClick(Sender: TObject);
//--------------------------------------------------------
// Displays EPANET run status report when
// Report|Status selected
//---------------------------------------------------------
begin
// Check if Status Report form already exists
  if FormExists('StatusForm') then Exit;

// Otherwise create it
  if FileExists(TempReportFile) then
    with TStatusForm.Create(self) do
    try
      Caption := TXT_STATUS_REPORT;
      RefreshStatusReport;
      SetFocus;
    finally
    end;
end;


procedure TMainForm.MnuReportEnergyClick(Sender: TObject);
//--------------------------------------------------------
// Displays an Energy Report form when
// Report|Energy is selected
//--------------------------------------------------------
begin
// No report if no pumps in network
  if (Npumps = 0) then Uutils.MsgDlg(MSG_NO_PUMPS, mtInformation, [mbOK], self)

// Check if Energy Report form already exists
  else if FormExists('EnergyForm') then Exit

// Otherwise create & refresh the energy report
  else with TEnergyForm.Create(self) do
  try
    RefreshEnergyReport;
  finally
  end;
end;


procedure TMainForm.MnuReportReactionClick(Sender: TObject);
//----------------------------------------------------------
// Displays a Reactions Report form when
// Report|Reactions is selected
//----------------------------------------------------------
var
  GraphSelection: TGraphSelection;
begin
  with GraphSelection do
  begin
    GraphType := REACTRATEPLOT;
    VarType := 0;
    ObjectType := 0;
    Period := 0;
    Items := TStringList.Create;
  end;
  with TGraphForm.Create(self) do
  try
    if CreateGraph(GraphSelection) then Show
    else Close;
  finally
    GraphSelection.Items.Free;
  end;
end;


procedure TMainForm.MnuReportCalibrationClick(Sender: TObject);
//-------------------------------------------------------------
// Generates a Calibration Report when
// Report|Calibration is selected
//-------------------------------------------------------------
var
  RptType: Integer;  // Report type - nodes or links
  RptVar:  Integer;  // Report variable
begin
// Display Calibration Selection dialog form to select
// variable for Calibration Report
  RptType := NONE;
  with TCalibOptionsForm.Create(self) do
  try
    if VariablesList.Items.Count = 0 then
      Uutils.MsgDlg(MSG_NO_CALIB_DATA, mtInformation, [mbOK], self)
    else if ShowModal = mrOK then GetOptions(RptType, RptVar)
  finally
    Free;
  end;

// Create Calibration Report form for selected variable
  if RptType <> NONE then with TCalibReportForm.Create(self) do
  try
    CreateCalibReport(RptType, RptVar);
  finally
  end;
end;


procedure TMainForm.MnuReportFullClick(Sender: TObject);
//-------------------------------------------------------------
// Generates a Full Report to file when
// Report|Full is selected
//-------------------------------------------------------------
begin
  Ureport.CreateFullReport;
end;


procedure TMainForm.MnuGraphClick(Sender: TObject);
//-------------------------------------------------
// Displays the Graph Selection dialog when
// Report|Graph selected
//-------------------------------------------------
begin
//Create dialog if it isn't already showing
  if not FormExists('GraphSelectForm') then
    with TGraphSelectForm.Create(self) do
  try
    Show;
  finally
  end;
end;


procedure TMainForm.MnuTableClick(Sender: TObject);
//---------------------------------------------------------
// Displays the Table Selection dialog and creates a table
// when Report|Table is selected
//---------------------------------------------------------
var
  TableOptions: TTableOptions;
begin
// Display Table Selection dialog form
  with TTableOptionsForm.Create(self) do
  try
    LoadOptions(DefTableOptions);
    if ShowModal = mrOK then
      UnloadOptions(TableOptions)
    else
      TableOptions.TableType := NONE;
  finally
    Free;
  end;

// If a table was defined, then create it
  if TableOptions.TableType <> NONE then
  with TTableForm.Create(self) do
  try
    CreateTable(TableOptions);
  finally
  end;
end;


procedure TMainForm.MnuReportOptionsClick(Sender: TObject);
//---------------------------------------------------------
// Displays the appropriate options selection form
// when Report|Options is selected
//---------------------------------------------------------
begin
  if (ActiveMDIChild is TGraphForm) then
    with ActiveMDIChild as TGraphForm do SetGraphOptions
  else if (ActiveMDIChild is TContourForm) then
    with ActiveMDIChild as TContourForm do SetContourOptions
  else if (ActiveMDIChild is TTableForm) then
    with ActiveMDIChild as TTableForm do SetTableOptions
  else if (ActiveMDIChild is TCalibReportForm) then
    with ActiveMDIChild as TCalibReportForm do SetCalibOptions;
end;


//===================================================================
//                       Window Menu Handlers
//===================================================================


procedure TMainForm.MnuWindowClick(Sender: TObject);
//--------------------------------------------------
// Disables Window|Close All menu item if only the
// Map and Browser are displayed when the Window
// menu is pointed to
//--------------------------------------------------
begin
  if MDIChildCount <= 2 then
    MnuCloseAll.Enabled := False
  else
    MnuCloseAll.Enabled := True;
  {$IFDEF FPC}
  RefreshWindowList;
  {$ENDIF}
end;

{$IFDEF FPC}
const
  WINLIST_TAG = 1000;

procedure TMainForm.RefreshWindowList;
//--------------------------------------------------------------
// Lazarus port: LCL has no TForm.WindowMenu, so the list of MDI
// child windows that Windows adds below the Window menu items
// (a separator, then "&1 Caption" ... with the active window
// checked, in the order the windows were created) is built here.
//--------------------------------------------------------------
var
  I, J, N: Integer;
  Item: TMenuItem;
  F: TCustomForm;
begin
  for I := MnuWindow.Count - 1 downto 0 do
    if MnuWindow.Items[I].Tag >= WINLIST_TAG then MnuWindow.Items[I].Free;
  N := MDIChildCount;
  SetLength(WindowListForms, N);
  for I := 0 to N - 1 do WindowListForms[I] := MDIChildren[I];
  // Sort by MDI child id (= creation order, as Windows lists them)
  for I := 1 to N - 1 do
  begin
    F := WindowListForms[I];
    J := I - 1;
    while (J >= 0) and (GetWindowLong(WindowListForms[J].Handle, GWL_ID) >
      GetWindowLong(F.Handle, GWL_ID)) do
    begin
      WindowListForms[J + 1] := WindowListForms[J];
      Dec(J);
    end;
    WindowListForms[J + 1] := F;
  end;
  if N = 0 then Exit;
  Item := TMenuItem.Create(Self);
  Item.Caption := '-';
  Item.Tag := WINLIST_TAG;
  MnuWindow.Add(Item);
  for I := 0 to N - 1 do
  begin
    if I >= 9 then Break;
    Item := TMenuItem.Create(Self);
    Item.Caption := '&' + IntToStr(I + 1) + ' ' + WindowListForms[I].Caption;
    Item.Tag := WINLIST_TAG + 1 + I;
    Item.Checked := WindowListForms[I] = ActiveMDIChild;
    Item.OnClick := WindowListClick;
    MnuWindow.Add(Item);
  end;
end;

procedure TMainForm.WindowListClick(Sender: TObject);
var
  I: Integer;
  F: TCustomForm;
begin
  I := TMenuItem(Sender).Tag - WINLIST_TAG - 1;
  if (I < 0) or (I > High(WindowListForms)) then Exit;
  F := WindowListForms[I];
  if F.WindowState = wsMinimized then
    SendMessage(ClientHandle, WM_MDIRESTORE, F.Handle, 0);
  SendMessage(ClientHandle, WM_MDIACTIVATE, F.Handle, 0);
end;
{$ENDIF}


procedure TMainForm.MnuArrangeClick(Sender: TObject);
//--------------------------------------------------------
// Arranges MDI child windows when Window|Arrange selected
//--------------------------------------------------------
var
  DockHeight: Integer;
begin
// Account for height of Toolbars
  if ControlBar1.Visible then DockHeight := ControlBar1.Height
  else DockHeight := 0;

// Arrange all MDI child windows
  if (MDIChildCount >= 2) then
  begin

  // First cascade all windows
    LockWindowUpdate(Handle);
    MapForm.RedrawOnResize := False;
    Cascade;
    MapForm.RedrawOnResize := True;

  // Then place Browser form in upper right
    if Assigned(BrowserForm) then with BrowserForm do
      {$IFDEF FPC}
      LazCompat.SetVCLBounds(BrowserForm,
        MainForm.ClientWidth - LazCompat.VCLWidth(BrowserForm) - 4, 0,
        LazCompat.VCLWidth(BrowserForm), LazCompat.VCLHeight(BrowserForm));
      {$ELSE}
      SetBounds(MainForm.ClientWidth - Width - 4, 0, Width, Height);
      {$ENDIF}

  // And place Map form in upper left
    if Assigned(MapForm) then with MapForm do
      {$IFDEF FPC}
      LazCompat.SetVCLBounds(MapForm, 0,0,
         MainForm.ClientWidth - LazCompat.VCLWidth(BrowserForm) - 4,
         MainForm.ClientHeight - DockHeight - MainForm.StatusPanel.Height - 4);
      {$ELSE}
      SetBounds(0,0,MainForm.ClientWidth - BrowserForm.Width - 4,
         MainForm.ClientHeight - DockHeight - MainForm.StatusPanel.Height - 4);
      {$ENDIF}
    LockWindowUpdate(0);
  end;
end;


procedure TMainForm.MnuCloseAllClick(Sender: TObject);
//----------------------------------------------------
// Closes all MDI children (except the Map and Browser)
// when Window|Close All is selected
//----------------------------------------------------
begin
  CloseForms;
end;


procedure TMainForm.MnuAboutClick(Sender: TObject);
//-------------------------------------------------
// Displays About form when Help|About selected
//-------------------------------------------------
begin
  with TAboutBoxForm.Create(self) do
  try
    ShowModal;
  finally
    Free;
  end;
end;


//===================================================================
//                     Toolbar Button Handlers
//===================================================================

procedure TMainForm.PopupMenu1Popup(Sender: TObject);
begin
  with PopupAutoLength do
    Caption := TXT_AUTOLENGTH + AutoLengthStatus[Ord(not AutoLength)];
end;


procedure TMainForm.PopupAutoLengthClick(Sender: TObject);
begin
  AutoLength := not AutoLength;
  ShowAutoLengthStatus;
end;


procedure TMainForm.TBOptionsClick(Sender: TObject);
//--------------------------------------------------
// OnClick handler for Options toolbar button.
//--------------------------------------------------
begin
  if (ActiveMDIChild is TMapForm) then
    MnuViewOptionsClick(Sender)
  else
    MnuReportOptionsClick(Sender);
end;


procedure TMainForm.TBDeleteClick(Sender: TObject);
//---------------------------------------------------------
// OnClick handler for Delete toolbar button -
// same as clicking Browser's Delete button.
//---------------------------------------------------------
begin
  with BrowserForm do
    if BtnDelete.Enabled then BtnDeleteClick(Sender);
end;


procedure TMainForm.ToolButton13Click(Sender: TObject);
//------------------------------------------------------
// OnClick handler for Full Extent button on Map Toolbar
//------------------------------------------------------
begin
  MapActionClick(MnuFullExtent);
end;


procedure TMainForm.ToolButton1Click(Sender: TObject);
//----------------------------------------------------
// OnClick handler for Map toolbar buttons -
// invokes ToolButtonClick procedure on Map Form.
// Tag property of ToolButton stores button code:
// ToolButton  Tag   Action
// ----------  ----  -----------------------------
//    1         11   Activate Map Selection tool
//    2         12   Activate Group Selection tool
//    3         13   Activate Map Panning tool
//    4         14   Activate Map Zoom In tool
//    5         15   Activate Map Zoom Out tool
//    14        16   Activate Vertex Selection tool
//    6-12     0-6   Activate Add Object tool
//----------------------------------------------------
begin
  TToolButton(Sender).Down := True;
  with MapForm do
  begin
    Show;
    SetFocus;
    ToolButtonClick(TToolButton(Sender).Tag);
  end;
end;


procedure TMainForm.SelectorButtonClick;
//---------------------------------------------
// Activates the Select tool button on toolbar.
//---------------------------------------------
begin
  ToolButton1.Down := True;
  MapForm.ToolButtonClick(ToolButton1.Tag);
end;


procedure TMainForm.PanButtonClick;
//---------------------------------------------
// Activates the Pan tool button on toolbar.
//---------------------------------------------
begin
  ToolButton3.Down := True;
  MapForm.ToolButtonClick(ToolButton3.Tag);
end;


//===================================================================
//              Most Recently Used (MRU) File Procedures
//===================================================================

procedure TMainForm.MRUUpdate(Sender: TObject; const AddFileName: String);
//-----------------------------------------------------------------------
// Updates MRU list when new file (AddFileName) is opened.
//-----------------------------------------------------------------------
var
  Index: Integer;
begin
  Index := 0;
  while Index < (MRUList.Count - 1) do
    if AddFileName = MRUList[Index] then
      MRUList.Delete(Index)
    else
      Index := Index + 1;
  while MRUList.Count > 3 do
    MRUList.Delete(MRUList.Count - 1);
  while MRUList.Count < 3 do
    MRUList.Add('');
  MRUList.Insert(0,AddFileName);
end;


procedure TMainForm.MRUDisplay(Sender: TObject);
//----------------------------------------------
// Displays MRU file list on File menu
//----------------------------------------------
begin
  MRU1.Caption := '&1 ' + ExtractFileName(MRUList[0]);
  MRU1.Visible := (MRUList[0] <> '');
  MRUSep.Visible := MRU1.Visible;
  MRU2.Caption := '&2 ' + ExtractFileName(MRUList[1]);
  MRU2.Visible := (MRUList[1] <> '');
  MRU3.Caption := '&3 ' + ExtractFileName(MRUList[2]);
  MRU3.Visible := (MRUList[2] <> '');
  MRU4.Caption := '&4 ' + ExtractFileName(MRUList[3]);
  MRU4.Visible := (MRUList[3] <> '');
end;


procedure TMainForm.MRUClick(Sender: TObject);
//----------------------------------------------
// OnClick handler for File|MRU File menu item -
// opens the selected file
//----------------------------------------------
var
  Index: Integer;
  Fname: String;
begin
  if DhHoldBlocked then Exit;   // ★[DH 0.71b 3차 G1]
  Index := TMenuItem(Sender).Tag;
  Fname := MRUList[Index];
  if not FileExists(Fname) then
    Uutils.MsgDlg(MSG_NO_INPUT_FILE, mtInformation, [mbOK])
  else if SaveFileDlg(Sender) <> mrCancel then
  begin
    ReadOnlyFlag := (HasAttr(Fname, faReadOnly));
    OpenFile(Sender, Fname);
  end;
end;


//===================================================================
//                    File Open & Save Procedures
//===================================================================

procedure TMainForm.OpenTextFileDialogPreview(Sender: TObject;
  Fname: String; var S: String; var WW: Boolean);
//-------------------------------------------------------------
// OnPreview handler for the OpenTextFileDialog component.
// Overrides the normal text file preview feature for .net
// files so that project Title and Notes are displayed.
// Fname is name of file being previewed, S holds the preview
// text, and WW is TRUE if text should be word-wrapped.
//-------------------------------------------------------------
var
  FileStream: TFileStream;
  Reader    : TReader;
  Signature : String;
  i         : Integer;
begin
// Create a file stream object
  S := '';
  try
    FileStream := TFileStream.Create(Fname, fmOpenRead or fmShareExclusive);
  except
    WW := False;
    Exit;
  end;

// Create a Reader object
  try
    Reader := TReader.Create(FileStream, $ff);
    try
       with Reader do
       try

      // Check if file is an EPANET .net file
        Signature := ReadString;
        if Trim(Signature) <> '<EPANET2>' then
          raise EReadError.Create(MSG_NOT_EPANET_FILE);

      // Skip over the component counts in the file
        ReadInteger;  //Version number
        for i := JUNCS to CNTRLS do ReadInteger;

      // Start reading the project's title and notes
        S := TXT_TITLE;
        S := S + #13 + ReadString + #13 + #13 + TXT_NOTES;
        ReadListBegin;
        while not EndOfList do S := S + #13 + ReadString;
        ReadListEnd;
        S := S + #13;
      except
        S := '';
      end;

    finally
      Reader.Free;
    end;

  finally
    FileStream.Free;
  end;

// Set word-wrapping true if any title/notes text is found
  WW := Length(S) > 0;
end;


procedure TMainForm.OpenFile(Sender: TObject; const Fname: String);
//----------------------------------------------------------------
// Opens an existing network data file named Fname.
//----------------------------------------------------------------
var
  I: Integer;
begin
// Close all output display forms
  CloseForms;

// Re-set file names
  InputFileName := Fname;
  SetCurrentDir(ExtractFileDir(Fname));
  if not DhReloading then             // (DH link RELOAD: keep the MRU list)
    MRUUpdate(Self,InputFileName);
  Caption := TXT_MAIN_CAPTION + ' - ' + ExtractFileName(InputFileName);

// Clear all existing data
  ClearAll;
  ShowRunStatus;

// If can't read data from input file then create a new project
  InputFileType := Ufileio.OpenProject(InputFileName);
  if InputFileType = iftNone then
  begin
    MnuNewClick(Sender);
    Exit;
  end;

// Check that backdrop map named in input file actually exists
  FindBackdropFile;

// Reset printed page properties
  PageSetup;

// Update variable units & Browser's map page
  Uinput.UpdateAllUnits;
  AutoLength := False;
  ShowAutoLengthStatus;
  BrowserForm.InitMapPage;

// Initialize current item for each object category in database
  for I := JUNCS to CURVES do
  begin
    if Network.Lists[I].Count = 0 then
      CurrentItem[I] := -1
    else
      CurrentItem[I] := 0;
  end;
  BrowserForm.UpdateBrowser(JUNCS,CurrentItem[JUNCS]);

// Re-scale and redraw network & overview map
  MapForm.Map.Options := MapOptions;
  MapForm.Map.Rescale(MapDimensions);
  MapForm.OpenMapBackdrop;
  RefreshMapForm;
  OVMapForm.Rescale;
end;


procedure TMainForm.FindBackdropFile;
//-----------------------------------------------------
// Let's user search for backdrop file
//-----------------------------------------------------
begin
  if  (Length(MapBackdrop.Filename) > 0)
  and (not FileExists(MapBackdrop.Filename))then
  begin
    if Uutils.MsgDlg(MSG_NO_BACKDROP + MapBackdrop.Filename + MSG_FIND_BACKDROP,
    mtError, [mbYes,mbNo]) = mrYes then
    begin
      with OpenPictureDialog do
      begin
        Filename := ExtractFileName(MapBackdrop.Filename);
        if Execute then MapBackdrop.Filename := Filename
        else MapBackdrop := DefMapBackdrop;
      end;
    end
    else MapBackdrop := DefMapBackdrop;
  end;
end;

function TMainForm.SaveFileDlg(Sender: TObject): Integer;
//-----------------------------------------------------
// Checks if user wants to save current project to file
//-----------------------------------------------------
begin
// Have user confirm the save operation
  // ★[DH 0.71b 3차 G1] EXPORT 가 바꿔 넣기를 기다리는 동안은 쓰기 앞에 끈 고침(보내는 중)도 고친 것
  if not ReadOnlyFlag and (HasChanged or DhLink.DhHoldChanged) then
  begin
    Result := Uutils.MsgDlg(TXT_SAVE_CHANGES,mtConfirmation,mbYesNoCancel, self);
    if Result = mrYes then MnuSaveClick(Sender);
  end
  else Result := mrNo;
end;


procedure TMainForm.SaveFile(Fname: String);
//------------------------------------------------
// Saves project in NET format to file Fname
//------------------------------------------------
begin
// Append .net extension to file name if none exists
  if ExtractFileExt(Fname) = '' then Fname := Fname + '.net';

// Check if project file is read-only
  if ReadOnlyFlag
  and (CompareText(Fname,InputFileName) = 0)
  then Uutils.MsgDlg(
    ExtractFileName(InputFileName) + MSG_READONLY, mtInformation, [mbOK])

// Save project under new name
  else
  begin
    Ufileio.SaveProject(Fname);
    InputFileName := Fname;
    InputFileType := iftNET;
    Caption := Txt_MAIN_CAPTION + ' - ' + ExtractFileName(InputFileName);
    MRUUpdate(Self,InputFileName);
    // ★[DH 0.71b 검토 F2] 연동 중: 저장이 끄기 전의 고침을 «캐드로 안 감»에 남김(DhLink.DhSaving)
    DhLink.DhSaving;
    HasChanged := False;
    ReadOnlyFlag := False;
  end;
end;


procedure TMainForm.ClearAll;
//---------------------------------------------
// Clears the entire network database
// (Called when File|New or File|Open selected)
//---------------------------------------------
var
  i: Integer;
begin
// ★[DH 0.71b 검토 N1] 망을 새로 열거나 지우면 마지막 EXPORT 파일은 이 망이 아님
  DhLink.DhExportForget;
// Clear all output and input data
  Uoutput.ClearOutput;
  DeleteTempFiles;
  Network.Clear;

// Hide the Property Editor
  PropEditForm.Hide;
  EditorObject := -1;
  EditorIndex := -1;

// Read project defaults from the INI file
// and reset units of all display variables
  Uinifile.ReadDefaults;
  Uinput.UpdateAllUnits;
  Uinput.UpdateQualParam;
  ShowAutoLengthStatus;

// Clear the Network Map and the Browser
  MapForm.Map.Options := MapOptions;
  MapForm.ClearMap;
  BrowserForm.InitDataPage;
  BrowserForm.InitMapPage;

// Reset printed page layout
  InitPageLayout;

// Initialize current item and next ID
// number for each object category
  for i := JUNCS to CURVES do
  begin
    CurrentItem[i] := -1;
    NextID[i] := IDIncrement;
  end;

// Clear all calibration file and location information
  for i := Low(NodeCalibData) to High(NodeCalibData) do
  begin
    NodeCalibData[i].FileName := '';
    NodeCalibData[i].Locations.Clear;
  end;
  for i := Low(LinkCalibData) to High(LinkCalibData) do
  begin
    LinkCalibData[i].FileName := '';
    LinkCalibData[i].Locations.Clear;
  end;

// Reset the HasChanged flag
  HasChanged := False;
  MainForm.SelectorButtonClick;
end;


procedure TMainForm.CreateTempFiles;
//-----------------------------------------------------
// Creates temporary files that begin with letters 'en'
//-----------------------------------------------------
begin
  TempInputFile  := Uutils.GetTempFile(TempDir,'en');
  TempReportFile := Uutils.GetTempFile(TempDir,'en');
  TempOutputFile := Uutils.GetTempFile(TempDir,'en');
end;


procedure TMainForm.DeleteTempFiles;
//---------------------------------
// Deletes temporary files.
//---------------------------------
begin
  SysUtils.DeleteFile((TempInputFile));
  SysUtils.DeleteFile((TempReportFile));
  SysUtils.DeleteFile((TempOutputFile));
end;


//===================================================================
//                     Form-Related Procedures
//===================================================================

function TMainForm.FormExists(const Name: String): Boolean;
//---------------------------------------------------------
// Checks if form with given name already exists
//---------------------------------------------------------
var
  i: Integer;
begin
  Result := False;
  for i := 0 to Screen.FormCount - 1 do
  begin
    if Screen.Forms[i].Name = Name then
    begin
      with Screen.Forms[i] do
      begin
        WindowState := wsNormal;
        Show;
        SetFocus;
      end;
      Result := True;
      Exit;
    end;
  end;
end;


procedure TMainForm.CreateGraph(GraphSelection: TGraphSelection);
//---------------------------------------------
// Creates a new graph form
//---------------------------------------------
begin
  if GraphSelection.GraphType = CONTOURPLOT then
  begin
    with TContourForm.Create(self) do
    try
      if CreateContourPlot(GraphSelection) then Show
      else Close;
    finally
    end;
  end
  else
  begin
    with TGraphForm.Create(self) do
    try
      if CreateGraph(GraphSelection) then Show
      else Close;
    finally
    end;
  end;
end;


procedure TMainForm.CloseForms;
//----------------------------------------------
// Closes all forms (except for Map and Browser)
//----------------------------------------------
var
  I : Integer;
begin
// Close MDI child forms
   for I := MDIChildCount - 1 downto 0 do
   begin
     if (MDIChildren[I] is TMapForm)
     or (MDIChildren[I] is TBrowserForm)
     then continue;
     MDIChildren[I].Close;
     MDIChildren[I].Free;
   end;

// Hide overview map if visible
  if MnuOVMap.Checked then
  begin
    MnuOVMap.Checked := False;
    OVMapForm.Hide;
  end;

{*** Updated 8/12/00 ***}
// Hide Map Query and Find forms if visible
  with QueryForm do
  begin
    Close;
    Clear;
  end;
  with FindForm do
  begin
    Close;
    Clear;
  end;

// Remove Graph selection dialog if visible
  if FormExists('GraphSelectForm') then
    with Screen.ActiveForm as TGraphSelectForm do Close;
end;


procedure TMainForm.RefreshMapForm;
//--------------------------------------------------------
// Refreshes Map form after new network data is retreived.
//--------------------------------------------------------
begin
  Uoutput.SetNodeColors;
  Uoutput.SetLinkColors;
  MapForm.RedrawMap;
end;


procedure TMainForm.RefreshForms;
//-----------------------------------------------
// Refreshes all open output display forms
// after new analysis is made.
//-----------------------------------------------
var
  I: Integer;
begin
   for I := MDIChildCount - 1 downto 0 do
   begin
     if (MDIChildren[I] is TGraphForm) then
       with MDIChildren[I] as TGraphForm do RefreshGraph;
     if (MDIChildren[I] is TContourForm) then
       with MDIChildren[I] as TContourForm do RefreshContourPlot;
     if (MDIChildren[I] is TTableForm) then
       with MDIChildren[I] as TTableForm do RefreshTable;
     if (MDIChildren[I] is TStatusForm) then
       with MDIChildren[I] as TStatusForm do RefreshStatusReport;
     if (MDIChildren[I] is TCalibReportForm) then
       with MDIChildren[I] as TCalibReportForm do RefreshCalibReport;
     if (MDIChildren[I] is TEnergyForm) then
       with MDIChildren[I] as TEnergyForm do RefreshEnergyReport;
   end;
end;


procedure TMainForm.InitPageLayout;
//---------------------------------
// Initializes printed page layout
//---------------------------------
begin
  with PageLayout do
  begin
    LMargin := 1.0;
    TMargin := 1.5;
    RMargin := 1.0;
    BMargin := 1.0;
  end;
  with PageSetupDialog do
  begin
    Header.Text := '';
    Header.Alignment := taCenter;
    Header.Enabled := True;
    Footer.Text := TXT_MAIN_CAPTION;
    Footer.Alignment := taLeftJustify;
    Footer.Enabled := True;
    PageNumbers := pnLowerRight;
  end;
  TitleAsHeader := True;
  Orientation := Ord(poPortrait);
end;


procedure TMainForm.PageSetup;
//-----------------------------------------------------------------
// Transfers page margins & header/footer options to Printer object
//-----------------------------------------------------------------
var
  Y: Single;
  Justify: TJustify;
begin
  if Printer.Printers.Count > 0 then with thePrinter do
  begin
  // Set printer orientation
    SetOrientation(TPrinterOrientation(Orientation));

  // Set page margines
    with PageLayout do
      SetMargins(TMargin,BMargin,LMargin,RMargin);

    with PageSetupDialog do
    begin
    // Define header line (0.5 inches above top margin)
      Justify := TJustify(Ord(Header.Alignment));
      SetHeaderInformation(1,PageLayout.TMargin-0.5,Header.Text,Justify,
        'Arial',14,[fsBold]);
      SetHeaders(Header.Enabled);

    // Define footer line (0.5 inches from bottom of page)
      Justify := TJustify(Ord(Footer.Alignment));
      SetFooterInformation(1,GetPageHeight-0.5,Footer.Text,Justify,
        'Arial',10,[fsBold, fsItalic]);
      SetFooters(Footer.Enabled);

    // Set page number location
      Justify := jRight;
      if PageNumbers in [pnUpperLeft, pnLowerLeft] then Justify := jLeft;
      if PageNumbers in [pnUpperCenter, pnLowerCenter] then Justify := jCenter;
      Y := 0.5;
      if PageNumbers in [pnLowerLeft, pnLowerCenter, pnLowerRight] then
        Y := GetPageHeight-0.5;
      SetPageNumberInformation(Y,'Page ',Justify,'Arial',10,[]);
      SetPageNumbers(not (PageNumbers = pnNone));
    end;
  end;
end;


//===================================================================
//                       Progress Bar Procedures
//===================================================================

procedure TMainForm.ShowProgressBar(const Msg: String);
//-----------------------------------------------------
// Activates the ProgressBar by hiding the StatusBar
// panel and making the ProgressBar panel visible
//-----------------------------------------------------
var
  W: Integer;
begin
// Display message on ProgressBar's panel
  W := Canvas.TextWidth(Msg) + 2;
  ProgressPanel.Caption := Msg;

// Position ProgressBar to right of message
  ProgressBar.Left := W;
  ProgressBar.Position := 0;

// Switch visibility of StatusBar and ProgressBar panels
  StatusPanel.Visible := False;
  ProgressPanel.Visible := True;
  ProgressPanel.Update;
end;


procedure TMainForm.HideProgressBar;
//------------------------------------------------
// Hides the ProgressBar by switching visibility
// of ProgressBar panel and StatusBar panel
//------------------------------------------------
begin
  ProgressPanel.Visible := False;
  StatusPanel.Visible := True;
end;


procedure TMainForm.UpdateProgressBar(var Count: Integer;
            const StepSize: Integer);
//--------------------------------------------------------
// Updates display of ProgressBar's meter
//--------------------------------------------------------
begin
  Inc(Count);
  if Count >= StepSize then
  begin
    Count := 0;
    ProgressBar.StepIt;
  end;
end;


//===================================================================
//                       Run Simulation Procedure
//===================================================================


procedure TMainForm.RunSimulation;
//--------------------------------
// Runs an EPANET simulation
//--------------------------------
begin
  DhLink.DhRunning := True;   // (DH link: hold back a WM_CLOSE until done)
  DhLink.DhRunReported := False;
  try

// Clear all previous results
  Uoutput.ClearOutput;
  BrowserForm.InitMapPage;
  RunStatus := rsNone;
  ShowRunStatus;

// Create temporary files
  DeleteTempFiles;
  CreateTempFiles;

// Display simulation dialog form
  with TSimulationForm.Create(self) do
  try
    ShowModal;
  finally
    Free;
  end;

// Delete temporary files if run ended prematurely
  if (RunStatus = rsShutdown)               //Fatal error in solver DLL
  or (RunStatus = rsCancelled) then         //User cancelled run
  begin
    DeleteTempFiles;
  end;

// Set RunFlag if run produced results
  if RunStatus in [rsSuccess, rsWarning] then
    RunFlag := True;
  if RunStatus = rsError then MnuReportStatusClick(Self);

// Retrieve results if run was successful
  if RunFlag then
  begin
    Screen.Cursor := crHourGlass;
    ShowRunStatus;
    Uoutput.GetBasicOutput;
    BrowserForm.EnableTimeControls;
    Screen.Cursor := crDefault;
  end;

// Refresh map display and all existing output display forms
  BrowserForm.RefreshMap;
  MapForm.DrawNodeLegend;
  MapForm.DrawLinkLegend;
  RefreshForms;

// Display any warning messages in Status Report
  if RunStatus = rsWarning then
  begin
    MnuReportStatusClick(Self);
    if ActiveMDIChild is TStatusForm then
      TStatusForm(ActiveMDIChild).SelectText(TXT_WARNING);
  end;

// DH link: report the result now that everything is loaded and drawn
// (a failure was already reported by the Run Status window)
  if DhLink.DhActive and not DhLink.DhRunReported then
    case RunStatus of
      rsSuccess, rsWarning:
                      DhLink.DhReportRun(True, '');
      rsShutdown:     DhLink.DhReportRun(False, TXT_STATUS_SHUTDOWN);
      rsWrongVersion: DhLink.DhReportRun(False, TXT_STATUS_WRONGVERSION);
      rsFailed:       DhLink.DhReportRun(False, TXT_STATUS_FAILED);
      rsError:        DhLink.DhReportRun(False, TXT_STATUS_ERROR);
      rsCancelled:    DhLink.DhReportRun(False, TXT_STATUS_CANCELLED);
      else            DhLink.DhReportRun(False, TXT_STATUS_NONE);
    end;

  finally
    DhLink.DhRunning := False;
  end;
  if DhLink.DhTakePendingClose then PostMessage(Handle, WM_CLOSE, 0, 0);
end;


//===================================================================
//     DH link: commands from the DH pipe add-in (Civil 3D)
//     (not part of the original EPANET2W -- see DhLink.pas)
//===================================================================

procedure TMainForm.DhHello(Data: PtrInt);
//-----------------------------------------------------------------
// Sent once the main window is up and the file is open.
//-----------------------------------------------------------------
begin
  DhLink.DhEndQuiet;
  // the selection made by opening the file is not a change to report
  DhLink.DhSetKnown(DhLink.DhSelText(CurrentList, CurrentItem[CurrentList]));
  DhLink.DhSend('HELLO ' + IntToHex(PtrUInt(Handle), 8));
  // commands this build understands beyond the first set (an add-in
  // that gets no CAPS falls back to RELOAD followed by RUN)
  // (PIN = 지도 · 브라우저 고정 켜고 끄기 — JACK 1205 «창 분리»)
  // (TIME = 보고 시각 맞추기 — 캐드는 이것이 있을 때만 TIME 을 보냄 · 1206)
  // (RELOADNO = 마지막 EXPORT 뒤 고친 것이 있으면 RELOAD 를 안 하고 알림 · 0.71)
  // (ADD = 바뀐 것만 넣기 · 묶음(ADDJUNC · ADDPIPE · SETPIPE · SETJUNC · MOVENODE · DELLINK ·
  //  DELNODE · MARK — DhEdit.pas) · 답 ADDOK · ADDFAIL — JACK 1211 «즉각»)
  DhLink.DhSend('CAPS RELOADRUN EXPORT PIN TIME RELOADNO EDIT ADD');
  // 절점 크기(View > Options) — 캐드의 절점 기호도 같은 크기로(JACK 1210)
  DhLink.DhSend('NODESIZE ' + IntToStr(MapForm.Map.Options.NodeSize));
  DhLink.DhSend('LINKSIZE ' + IntToStr(MapForm.Map.Options.LinkSize));
  // docked in the add-in: the Network Map and the Browser stay where
  // Arrange puts them (the mouse cannot move or resize them) —
  // 캐드가 «창 분리»면 PIN 0 으로 풂(DhCommand)
  DhLink.DhPin(MapForm.Handle);
  DhLink.DhPin(BrowserForm.Handle);
end;

procedure TMainForm.DhCommand(const Cmd: String);
//-----------------------------------------------------------------
// Executes one command line received from the add-in.
//-----------------------------------------------------------------
var
  Verb, Arg: String;
  P: Integer;
  Bad: Boolean;
begin
  // ★[JACK 1211 «즉각»] 바뀐 것만 넣는 묶음(여러 줄 = 한 묶음 · 한 줄 편집 명령도) — DhEdit.pas
  if Pos(#10, Cmd) > 0 then
  begin
    DhEdit.DhApplyBatch(Cmd);
    Exit;
  end;
  P := Pos(' ', Cmd);
  if P > 0 then
  begin
    Verb := UpperCase(Copy(Cmd, 1, P - 1));
    Arg := Trim(Copy(Cmd, P + 1, MaxInt));
  end
  else
  begin
    Verb := UpperCase(Trim(Cmd));
    Arg := '';
  end;
  if Verb = 'PING' then DhLink.DhSend('PONG')
  else if DhEdit.DhIsEditVerb(Verb) then DhEdit.DhApplyBatch(Cmd)
  else if Verb = 'SELECT' then
  begin
    P := Pos(' ', Arg);
    if P > 0 then
      DhSelect(UpperCase(Copy(Arg, 1, P - 1)) = 'LINK',
               Trim(Copy(Arg, P + 1, MaxInt)));
  end
  else if Verb = 'EDIT' then
  begin
    // [DH 1210] EDIT LINK|NODE <ID>: SELECT + the Property Editor
    // (a double-click in the drawing = a double-click on the map)
    P := Pos(' ', Arg);
    if P > 0 then
    begin
      DhSelect(UpperCase(Copy(Arg, 1, P - 1)) = 'LINK',
               Trim(Copy(Arg, P + 1, MaxInt)));
      BrowserForm.BtnEditClick(Self);
    end;
  end
  else if (Verb = 'RELOAD') or (Verb = 'RELOADRUN') then
  begin
    // RELOADRUN = RELOAD and RUN as one command. A RUN sent right after
    // RELOAD is lost when reloading takes longer than the sender's 1 s
    // wait (measured 2026-12-04 with 59,513 pipes: no run in 9 of 9 tries).
    // ★[DH 0.71 RELOADNO] 마지막 EXPORT 뒤에 고친 것(아직 캐드로 안 감)이 있으면
    // 다시 읽지 않음(RELOADRUN 이면 Run 도) — 캐드가 앞 고침을 받아 고치고 다시
    // 보내는 동안(큰 망은 몇 초) 한 다음 고침이 다시 읽기에 말없이 사라지던 것.
    // 대신 RELOADNO + CHANGED → 캐드가 EXPORT 로 받아 가서 다시 보냄.
    // ★[DH 0.71b 검토 F3] 속성 창 글 칸 · 고르기 칸에 치던 값(Enter 전)은 원본이 창을
    // 떠날 때(TPropEditForm.FormDeactivate)처럼 먼저 확정 → 고친 것이라 RELOADNO.
    // 잘못된 값이면 확정 못 함 — 다시 읽어 말없이 버리지 않고 RELOADNO(아래 G4).
    // ★[DH 0.71b 3차 G4] 틀린 값이면 오류 창을 띄우지 않고 상태 표시줄 알림 · 곧 RELOADNO ·
    // 치던 값은 편집 칸에 그대로 — 오류 창이 캐드 뒤에 가려지면 사람이 닫을 때까지 RELOADNO 가
    // 늦어졌음. 맞는 값이면 원본처럼 확정(F3).
    if (Arg <> '') and FileExists(Arg) then
    begin
      Bad := False;
      if PropEditForm.Visible then
      begin
        PropEditForm.Editor.Quiet := True;
        Uutils.DhQuietErrors := True;
        try
          Bad := not PropEditForm.Editor.IsValid;
        finally
          PropEditForm.Editor.Quiet := False;
          Uutils.DhQuietErrors := False;
        end;
        if Bad and DhLink.DhDirty then
          MapForm.DhShowNote('속성 창 값이 틀림 — 고친 뒤 캐드가 다시 보냄')
        else if Bad then
          MapForm.DhShowNote('속성 창 값이 틀림 — 고치거나 창을 닫으면 캐드 관망을 읽음');
      end;
      // ★[DH 0.71.2 I1] 틀린 값만 있고 캐드로 안 간 고침은 없음 → 거절하지 않고 미룸
      // (RELOADNO → 캐드 EXPORT · 다시 보냄 → 또 거절 … 되풀이 막음 · DhDefer)
      // ★[검토 1207 M5] 약 30초 미뤘으면 RELOADNO 로 넘김(줄의 다른 명령이 풀림 — 캐드가 다시 보내면 또 미룸)
      if Bad and not DhLink.DhDirty and DhLink.DhDefer(Cmd) then
        // 미룸
      else if Bad or DhLink.DhDirty then
      begin
        DhLink.DhDeferDone;
        DhLink.DhReloadRefused;
      end
      else
      begin
        DhLink.DhDeferDone;
        DhReload(Arg);
        if Verb = 'RELOADRUN' then DhRun;
      end;
    end;
  end
  else if Verb = 'RUN' then DhRun
  else if Verb = 'EXPORT' then DhExport(Arg)
  else if Verb = 'ARRANGE' then MnuArrangeClick(Self)
  // ★[JACK 1205 «창 분리»] PIN 0 = 지도 · 브라우저 고정 풂(원본처럼 옮기기 · 크기
  // 바꾸기) · PIN 1 = 다시 고정(기본). 그 밖의 값은 무시.
  else if Verb = 'PIN' then
  begin
    if Arg = '0' then DhLink.DhSetPinned(False)
    else if Arg = '1' then DhLink.DhSetPinned(True);
  end
  else if Verb = 'TIME' then DhTime(Arg);
end;

procedure TMainForm.DhTime(const Arg: String);
//-----------------------------------------------------------------
// ★[DH 1206 «보고 시각 맞추기»] TIME <k>: 보고 시각을 k 번째(Browser 시각
// 목록 차례 · 0 = 첫 보고 시각 · CurrentPeriod)로 — 사람이 목록에서 고를 때와
// 같은 길(TBrowserForm.TimeListBoxClick: 지도 색 · 흐름 화살표 · 시간 범례 ·
// 질의 · 속성 창 값). 해석 결과가 없거나 k 가 목록 밖 · 수가 아니면 무시.
// 따르는 동안은 조용히(DhBeginQuiet) — 받은 TIME 을 캐드로 되보내지 않음.
//-----------------------------------------------------------------
var
  K: Integer;
begin
  K := StrToIntDef(Arg, -1);
  if not RunFlag then Exit;
  with BrowserForm do
  begin
    if not TimeListBox.Enabled or (K < 0) or (K >= TimeListBox.Items.Count) then Exit;
    DhLink.DhBeginQuiet;
    try
      TimeListBox.ItemIndex := K;
      TimeListBoxClick(TimeListBox);
    finally
      DhLink.DhEndQuiet;
    end;
  end;
end;

procedure TMainForm.DhExport(const Fname: String);
//-----------------------------------------------------------------
// EXPORT <inp>: writes the network as it is now, with the map
// (File|Export|Network), for the add-in to take the changes made
// here (values and shape). The changed flag is then reset, so that
// the next change sends CHANGED again. Answers EXPORTED <inp>.
// ★[DH 0.71b 검토 F6] 못 쓰면 EXPORTFAIL <까닭>(한 줄) — 파일을 못 만들면 OS 가 말한
// 까닭과 경로(원본 ExportDataBase 는 «File not open» 만 남김). 사람에게도 상태 표시줄로
// 알림: 고친 것이 캐드로 못 가 그동안 캐드의 RELOAD 는 RELOADNO 로 거절됨.
// ★[DH 0.71b 검토 N1] 캐드는 EXPORTED 를 받을 때까지 같은 EXPORT 를 다시 부탁함(H1) —
// 전: 첫 EXPORT 를 쓰는 사이 닿은 같은 부탁(큐가 비어 합쳐지지 않음)이 같은 파일을 처음부터
// 다시 써, EXPORTED 를 받고 읽는 캐드가 잘린 INP 를 받을 수 있었음.
//  · 같은 폴더의 <이름>.tmp 에 다 쓴 뒤 원래 이름으로 바꿔 넣음(MoveFileEx) — 읽는 쪽은 늘
//    온전한 파일.
//  · 마지막 EXPORT 뒤 고친 것이 없고 그때 쓴 파일이 그대로면 다시 쓰지 않고 EXPORTED 만.
// ★[DH 0.71b 검토 Q1] 캐드가 원래 파일을 읽는 동안엔 바꿔 넣기가 실패(5 · 큰 망 · NAS 면
// 1초를 넘음) → 0.1초마다 약 10초까지 다시 · 그사이 메시지를 돌려 화면이 멈추지 않음
// (캐드 명령은 줄에서 기다림 · 창 닫기는 뒤로 — DhLink.DhHoldQueue). 고침 표시는 쓰기 앞에
// 끔: 그사이 사람이 고친 것은 «캐드로 안 간 고침»으로 남음. 끝내 못 쓰면 앞 표시를 되살림.
//-----------------------------------------------------------------
var
  H  : THandle;
  Why, Tmp: String;
  Err: DWORD;
  Gen: Integer;
  WasChanged, WasDirty, Same: Boolean;
  T0, T1: QWord;
begin
  if Fname = '' then Exit;
  if DhLink.DhExportSame(Fname) then
  begin
    DhLink.DhSend('EXPORTED ' + Fname);
    Exit;
  end;
  DhLink.DhExportForget;      // 쓰는 동안은 «그대로» 아님
  Gen := DhLink.DhExportGen;
  WasChanged := HasChanged;
  WasDirty := DhLink.DhDirty;
  HasChanged := False;
  DhLink.DhChangedReset;
  Why := '';
  Tmp := Fname + '.tmp';
  H := FileCreate(Tmp);
  if H = feInvalidHandle then
    Why := SysErrorMessage(GetLastOSError) + ' ' + Fname
  else
  begin
    FileClose(H);
    try
      Uexport.ExportDataBase(Tmp, True);
    except
      on E: Exception do
        if E.Message <> '' then Why := E.Message else Why := E.ClassName;
    end;
    T0 := GetTickCount64;
    DhLink.DhHoldQueue(True, WasChanged);
    try
      while (Why = '') and not MoveFileExW(PWideChar(UnicodeString(UTF8Decode(Tmp))),
        PWideChar(UnicodeString(UTF8Decode(Fname))), MOVEFILE_REPLACE_EXISTING) do
      begin
        Err := GetLastError;
        if (GetTickCount64 - T0 >= 10000) or Application.Terminated then
          Why := SysErrorMessage(Err) + ' ' + Fname
        else
        begin
          // ★[DH 0.71b 3차 G3] 여기서 모달 창(해석 Run Status · 메시지 창 …)이 뜨면 닫힐 때까지
          // 돌아오지 않아 10초 한도도 멈춤 — 캐드는 기다림 · 다시 부탁(H1)으로 버팀.
          T1 := GetTickCount64;
          repeat
            // ★[DH 0.71b 3차] 다른 일(비동기 호출)이 낸 예외는 LCL 본 루프처럼 여기서 알리고 계속
            // 기다림 — 전: 이 EXPORT 밖으로 새어 답 없이 끝남(.tmp 남음 · 고침 표시 잃음 · 뒤에
            // 닫으면 답 없이 BYE).
            try
              Application.ProcessMessages;
            except
              Application.HandleException(Self);
            end;
            Sleep(10);
          until GetTickCount64 - T1 >= 100;
        end;
      end;
    finally
      DhLink.DhHoldQueue(False);
    end;
    if Why <> '' then SysUtils.DeleteFile(Tmp);
  end;
  if Why <> '' then
  begin
    // ★[DH 0.71b 3차 G1] 앞 고침 표시는 그사이 망이 그대로일 때만(세대 같음) 되살림 — 새 망이면 앞
    // 망의 표시를 새 망에 붙이지 않음.
    Same := Gen = DhLink.DhExportGen;
    if WasChanged and Same then HasChanged := True;
    DhLink.DhExportFailed(WasDirty and Same);
    Why := Trim(StringReplace(StringReplace(Why, #13, ' ', [rfReplaceAll]),
      #10, ' ', [rfReplaceAll]));
    DhLink.DhSend('EXPORTFAIL ' + Why);
    MapForm.DhShowNote('EXPORT 실패 — 고친 것이 캐드로 못 감: ' + Why);
    Exit;
  end;
  DhLink.DhExportDone(Fname, Gen);
  DhLink.DhSend('EXPORTED ' + Fname);
end;

function TMainForm.DhHoldBlocked: Boolean;
//-----------------------------------------------------------------
// ★[DH 0.71b 3차 G1] EXPORT 가 바꿔 넣기를 기다리며 메시지를 돌리는 동안 망을 바꾸는 메뉴
// (New · Open · 최근 파일 · 불러오기)는 막고 상태 표시줄에 알림 — 전: File › New 가 망을 비운
// 뒤 기다리던 같은 EXPORT 가 빈 망을 캐드로 보냄(검토 exp14).
//-----------------------------------------------------------------
begin
  Result := DhLink.DhHolding;
  if Result then MapForm.DhShowNote('캐드로 보내는 중 — 잠시 뒤 다시');
end;

procedure TMainForm.DhSelect(IsLink: Boolean; const ID: String);
//-----------------------------------------------------------------
// SELECT LINK|NODE <ID>: same result as View|Find (selection mode,
// object shown on the map, current object of the Browser) without the
// Find window. An unknown ID is ignored. The add-in asked for this
// selection, so no SEL message goes back.
//-----------------------------------------------------------------
var
  ObjType, Index: Integer;
  Found: Boolean;
begin
  if IsLink then Found := Uinput.FindLink(ID, ObjType, Index)
  else Found := Uinput.FindNode(ID, ObjType, Index);
  if not Found then Exit;
  DhLink.DhBeginQuiet;
  try
    SelectorButtonClick;
    DhShowOnMap(ObjType, Index);
    BrowserForm.UpdateBrowser(ObjType, Index);
  finally
    DhLink.DhEndQuiet;
  end;
  DhLink.DhSetKnown(DhLink.DhSelText(ObjType, Index));
end;

procedure TMainForm.DhShowOnMap(ObjType, Index: Integer);
//-----------------------------------------------------------------
// Pans the map so that the object is in view (as Dfind's
// UpdateMapDisplay, without its message boxes).
//-----------------------------------------------------------------
var
  P1, P2, P: TPoint;
  Xf, Yf   : Single;
  aNode1   : TNode;
  aNode2   : TNode;
begin
  with MapForm do
  begin
    if ObjType in [PIPES..VALVES] then
    begin
      aNode1 := Link(ObjType,Index).Node1;
      aNode2 := Link(ObjType,Index).Node2;
      if not (Map.GetNodePixPos(aNode1,P1))
      or not (Map.GetNodePixPos(aNode2,P2)) then Exit;
      P.X := (P1.X + P2.X) div 2;
      P.Y := (P1.Y + P2.Y) div 2;
      Xf := (aNode1.X + aNode2.X) / 2;
      Yf := (aNode1.Y + aNode2.Y) / 2;
    end
    else
    begin
      aNode1 := Node(ObjType,Index);
      if not Map.GetNodePixPos(aNode1,P) then Exit;
      Xf := aNode1.X;
      Yf := aNode1.Y;
    end;
    if PtInRect(Map.Window.MapRect,P) then Exit;
    with Map.Window do
    begin
      Woffset.X := Xf - Pwidth/PPW/2;
      Woffset.Y := Yf - Pheight/PPW/2;
    end;
    Map.RedrawBackdrop;
    RedrawMap;
    OVMapForm.ShowMapExtent;
  end;
end;

procedure TMainForm.DhReload(const Fname: String);
//-----------------------------------------------------------------
// RELOAD <inp>: opens the file again without asking to save, keeps
// the map's zoom window (unless the new network lies outside it)
// and the Browser's object type (and item, if it still exists).
//-----------------------------------------------------------------
var
  OldWin   : TMapWindow;
  OldList  : Integer;
  OldID    : String;
  Idx      : Integer;
  Z0       : Extended;
  I        : Integer;
  vx1, vy1, vx2, vy2: Extended;
  OldTool  : Integer;
  Cleared  : Boolean;
  VxType   : Integer;
  VxIdx    : Integer;
  VxID     : String;
begin
  if (Fname = '') or not FileExists(Fname) then Exit;
  DhLink.DhTimeCancel;
  OldTool := MapForm.CurrentTool;
  VxID := MapForm.DhVertexKeep(VxType, VxIdx);
  Cleared := DhLink.DhSelCleared;
  OldWin := MapForm.Map.Window;
  OldList := CurrentList;
  OldID := '';
  if (OldList >= JUNCS) and (OldList <= CURVES) and
     (CurrentItem[OldList] >= 0) and
     (CurrentItem[OldList] < Network.Lists[OldList].Count) then
    OldID := GetID(OldList, CurrentItem[OldList]);

  DhLink.DhBeginQuiet;
  try
    DhReloading := True;
    try
      HasChanged := False;
      OpenFile(Self, Fname);
    finally
      DhReloading := False;
    end;
    HasChanged := False;

    // Keep the zoom window if it still shows part of the network
    with MapForm.Map, Window do
    begin
      vx1 := OldWin.Woffset.X;
      vy1 := OldWin.Woffset.Y;
      vx2 := vx1 + OldWin.Pwidth / OldWin.PPW;
      vy2 := vy1 + OldWin.Pheight / OldWin.PPW;
      if (OldWin.PPW > 0) and
         (vx1 <= Dimensions.UpperRight.X) and (Dimensions.LowerLeft.X <= vx2) and
         (vy1 <= Dimensions.UpperRight.Y) and (Dimensions.LowerLeft.Y <= vy2) then
      begin
        Z0 := ZoomFactor[0];
        ZoomFactor := OldWin.ZoomFactor;
        ZoomFactor[0] := Z0;
        ZoomIndex := OldWin.ZoomIndex;
        // ★[JACK 1206] 배율은 그대로(휠로 전체 범위보다 줄인 화면도) · ZoomIndex ·
        // ZoomFactor 는 새 전체 범위(Z0 — 망이 커지거나 줄면 바뀜)에 맞춰 다시 —
        // 확대 % · Zoom Out · 개관 지도가 어긋나지 않게
        MapForm.DhSetZoom(OldWin.PPW);
        Woffset := OldWin.Woffset;
        RedrawBackdrop;
        MapForm.RedrawMap;
        OVMapForm.ShowMapExtent;
      end;
    end;

    // Keep the Browser's object type (and item)
    if (OldList >= JUNCS) and (OldList <= CURVES) and (OldList <> CurrentList) then
    begin
      Idx := CurrentItem[OldList];
      if OldID <> '' then
      begin
        I := Network.Lists[OldList].IndexOf(OldID);
        if I >= 0 then Idx := I;
      end;
      BrowserForm.UpdateBrowser(OldList, Idx);
    end
    else if (OldList >= JUNCS) and (OldList <= CURVES) and (OldID <> '') then
    begin
      I := Network.Lists[OldList].IndexOf(OldID);
      if I >= 0 then BrowserForm.UpdateBrowser(OldList, I);
    end;
  finally
    DhLink.DhEndQuiet;
  end;

  DhLink.DhChangedReset;

  // ★[DH 0.71 검토] 꺾인 점 고치기(Select Vertex) 중이었고 그 링크가 남아 있으면
  // 그 모드로(고른 꺾인 점 차례까지) — 캐드가 RELOAD 해도 Insert · 끌기를 이어 감
  // (전: 다시 열면 Select Object 로 돌아가 다음 Insert 가 헛돎)
  if VxID <> '' then MapForm.DhVertexResume(VxType, VxID, VxIdx);

  // ★[JACK 1205 Esc] Esc 로 고른 것을 다 풀었으면(캐드도 SEL NONE 을 앎) 다시
  // 읽어도 풀린 채 — Browser 의 현재 객체를 지도에 다시 강조하거나 SEL 로 보내지 않음
  if Cleared then MapForm.ChangeHiliteObject(-1, -1)
  // Report the selection if it is not what the add-in last knew
  else DhLink.DhSelected(CurrentList, CurrentItem[CurrentList]);

  // ★[JACK 1205 관 위 펌프 · 밸브 «다음 관에 또 찍을 수 있게»] 다시 열면
  // (ClearAll) 도구가 Select Object 로 돌아감 → 추가 도구(절점 · 배수지 · 탱크 ·
  // 관 · 펌프 · 밸브)였으면 단추 눌림까지 되살림(ADDON 뒤 캐드가 나눠 다시 보내도 이어 찍게)
  if OldTool in [JUNCS..VALVES] then
  begin
    case OldTool of
      JUNCS: ToolButton6.Down := True;
      RESERVS: ToolButton7.Down := True;
      TANKS: ToolButton8.Down := True;
      PIPES: ToolButton9.Down := True;
      PUMPS: ToolButton10.Down := True;
      else   ToolButton11.Down := True;
    end;
    MapForm.ToolButtonClick(OldTool);
  end;
end;

procedure TMainForm.DhRun;
//-----------------------------------------------------------------
// RUN: as Project|Run Analysis; the Run Status window closes by
// itself when the run succeeds (it stays up when the run fails).
//-----------------------------------------------------------------
begin
  DhLink.DhTimeCancel;
  DhLink.DhSilentRun := True;
  try
    RunSimulation;
  finally
    DhLink.DhSilentRun := False;
  end;
end;

procedure TMainForm.DhKeyDown(Sender: TObject; var Key: Word; Shift: TShiftState);
//-----------------------------------------------------------------
// ★[JACK 1205 «epanet 창 안에서 esc 키를 누를 경우 선택들이 취소되고
// select object 가 수행되게 해»] 연동(/dhlink)일 때만 거는 앱 전체의 키 훅
// (LCL 이 어느 컨트롤의 키든 맨 먼저 부름 — MDI 자식 창은 주 창의 KeyPreview
// 로는 못 봄). 초점이 지도 · Browser · 속성 창 · 다른 MDI 창(주 창 안) 어디에
// 있어도 Esc 면: 그리던 것 취소 · 고른 것(강조 · 영역) 풂 · 도구 = Select
// Object · 캐드에 SEL NONE(캐드 강조도 지움).
// 키는 그대로 흘려 보낸다 — 원본의 Esc 일(속성 창 목록의 Esc = 속성 창 닫기)도 그대로.
// 넘기는 것: 속성 창에서 값을 고치는 중(글 칸 · 고르기 칸 — 원본대로 그 편집
// 취소가 먼저, 다음 Esc 부터 여기) · 펼쳐진 고르기 칸(닫기가 먼저) · 모달 창 ·
// 주 창 밖에 떠 있는 창(찾기 · 개관 지도 등 — 원본 그대로).
//-----------------------------------------------------------------
var
  F: TCustomForm;
begin
  if (Key <> VK_ESCAPE) or (Shift * [ssCtrl, ssAlt] <> []) then Exit;
  if (Application.ModalLevel > 0) or not (Sender is TControl) then Exit;
  if (Sender is TCustomComboBox) and TCustomComboBox(Sender).DroppedDown then Exit;
  F := GetParentForm(TControl(Sender));
  if F = nil then Exit;
  if F = PropEditForm then
  begin
    if (Sender is TCustomEdit) or (Sender is TCustomComboBox) then Exit;
  end
  else if (F <> Self) and (F.FormStyle <> fsMDIChild) then Exit;
  MapForm.DhCancel;
  DhLink.DhClearSel;
end;


//===================================================================
//                       Status Bar Procedures
//===================================================================

procedure TMainForm.ShowAutoLengthStatus;
//--------------------------------------------------
// Displays cuurent value of AutoLength in StatusBar
//--------------------------------------------------
begin
  StatusBarPanel5.Caption := TXT_AUTOLENGTH + AutoLengthStatus[Ord(AutoLength)];
end;


procedure TMainForm.ShowRunStatus;
//-------------------------------------------------------
// Displays analysis success or failure icon in StatusBar
//-------------------------------------------------------
begin
  RunStatusBox.Refresh;
end;


procedure TMainForm.RunStatusBoxPaint(Sender: TObject);
//--------------------------------------------------------
// OnPaint handler for PaintBox in StatusBar that displays
// icon showing analysis success or failure (the two icons
// are stored in the ImageList control).
//--------------------------------------------------------
var
  index: Integer;
begin
  if not RunFlag then index := 0
  else if not UpdateFlag then index := 1
  else index := 2;
  ImageList.Draw(RunStatusBox.Canvas,0,0,index);
end;

procedure TMainForm.SetChangeFlags;
//-------------------------------------------------------
// Updates change flags after a change made to project.
// HasChanged: True if database has changed
// UpdateFlag: True if analysis results need updating
//-------------------------------------------------------
begin
  HasChanged := True;
  if RunFlag and not UpdateFlag then
  begin
    UpdateFlag := True;
    ShowRunStatus;
  end;
end;


//===================================================================
//                     Help System Procedures
//===================================================================

procedure TMainForm.MnuHelpTopicsClick(Sender: TObject);
begin
  HtmlHelp(GetDesktopWindow, Application.HelpFile, HH_DISPLAY_TOC, 0);
end;

procedure TMainForm.MnuHelpUnitsClick(Sender: TObject);
begin
  if UnitSystem = usUS then
    HtmlHelp(GetDesktopWindow, Application.HelpFile, HH_HELP_CONTEXT, 293)
  else
    HtmlHelp(GetDesktopWindow, Application.HelpFile, HH_HELP_CONTEXT, 308)
end;

procedure TMainForm.MnuHelpTutorialClick(Sender: TObject);
begin
  HtmlHelp(GetDesktopWindow, EpanetDir + TUTORFILE, HH_DISPLAY_TOC, 0);
end;

end.
