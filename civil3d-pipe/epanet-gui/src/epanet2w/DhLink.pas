unit DhLink;

{-------------------------------------------------------------------}
{   DH link (not part of the original EPANET2W).                    }
{                                                                   }
{   Real-time channel between this EPANET and the DH pipe add-in    }
{   in Civil 3D, by WM_COPYDATA (dwData = $44480001, UTF-8 text).   }
{   It is switched on only when the program is started with         }
{   /dhlink=<receiver window handle in hex>; without it nothing     }
{   here is hooked and the program behaves as the original.         }
{                                                                   }
{   EPANET -> CAD : HELLO <main window>, CAPS RELOADRUN EXPORT,     }
{                   SEL LINK|NODE <ID>, SEL NONE,                   }
{                   RUN <inp>|<out>, RUNFAIL <status>,              }
{                   CHANGED, EXPORTED <inp>, EXPORTFAIL <why>,      }
{                   ADDON PUMP|VALVE <x> <y> <gap> <pipe ID>,       }
{                   PONG, BYE                                       }
{   CAD -> EPANET : SELECT LINK|NODE <ID>, RELOAD <inp>, RUN,       }
{                   RELOADRUN <inp>, EXPORT <inp>, ARRANGE, PING    }
{                   (executed by TMainForm.DhCommand)               }
{                                                                   }
{   A received message is only copied and queued; the window        }
{   procedure answers 1 at once and the command runs afterwards,    }
{   so the sender (which waits at most 1 s) is never held up.       }
{-------------------------------------------------------------------}

{$mode delphi}

interface

uses
  Windows, Classes, SysUtils, Forms, ExtCtrls;

const
  DH_COPYDATA_ID = $44480001;

type
  TDhCommandEvent = procedure(const Cmd: String) of object;

var
  // Set while a RUN asked for by the CAD is running: the Run Status
  // window then closes by itself when the run succeeds.
  DhSilentRun: Boolean = False;

  // Set while a simulation runs. A WM_CLOSE that arrives meanwhile is
  // held back until the run (and its RUN/RUNFAIL message) has finished.
  DhRunning: Boolean = False;

  // Set once RUN/RUNFAIL has been sent for the current simulation.
  DhRunReported: Boolean = False;

// True when started with /dhlink=
function DhActive: Boolean;

// The input file named on the command line ('' if none). Without
// /dhlink this is ParamStr(1), as in the original.
function DhFileParam: String;

// Hooks the main window (receiving) and starts watching HasChanged.
procedure DhStart(MainWnd: HWND; OnCommand: TDhCommandEvent);

// Sends one line to the CAD window.
procedure DhSend(const S: String);

// "SEL ..." text for an object (Browser object type & index).
function DhSelText(ObjType, Index: Integer): String;

// Called whenever the Browser's current object changes: sends SEL when
// it differs from what was last sent (and not while DhBeginQuiet).
procedure DhSelected(ObjType, Index: Integer);

// Selection changes made while quiet are not reported.
procedure DhBeginQuiet;
procedure DhEndQuiet;

// The CAD already knows this selection (it asked for it).
procedure DhSetKnown(const SelText: String);

// ★[JACK 1205 Esc] 고른 것을 모두 풂 — SEL NONE(같은 것 연달아 금지)을 보내고
// 다음에 무엇을 고를 때까지 «풀림»으로 둔다(DhSelCleared — 캐드가 다시 보낸
// RELOAD 가 Browser 의 현재 객체를 다시 고르지 않게).
procedure DhClearSel;
function DhSelCleared: Boolean;

// Sends RUN <temp inp>|<temp out> (Ok) or RUNFAIL <StatusText>.
procedure DhReportRun(Ok: Boolean; const StatusText: String);

// HasChanged was just reset (RELOAD): the next change sends CHANGED.
procedure DhChangedReset;

// True (once) if a WM_CLOSE was held back during a run.
function DhTakePendingClose: Boolean;

// Pins a window (the Network Map, the Browser) while docked in the
// add-in: the mouse can no longer move or resize it -- its caption and
// borders sit right next to the dock's splitter and were often dragged
// by mistake. Arrange and the program itself still place it.
procedure DhPin(Wnd: HWND);

implementation

uses
  LazUTF8, Uglobals;

type
  TDhLink = class
  private
    FTarget: HWND;
    FMainWnd: HWND;
    FQueue: TStringList;
    FOnCommand: TDhCommandEvent;
    FTimer: TTimer;
    FRetry: TTimer;
    FLastChanged: Boolean;
    FLastSel: String;
    FCleared: Boolean;    // Esc 로 고른 것을 풀었고 그 뒤 아무것도 안 고름
    FQuiet: Integer;
    procedure ProcessQueue(Data: PtrInt);
    procedure WatchChanged(Sender: TObject);
    procedure RetryQueue(Sender: TObject);
  public
    constructor Create(ATarget: HWND);
    destructor Destroy; override;
  end;

var
  Link: TDhLink = nil;
  OldProc: Pointer = nil;   // the main form's LCL window procedure
  Parsed: Boolean = False;
  PendingClose: Boolean = False;
  TargetWnd: HWND = 0;
  FileArg: String = '';

procedure ParseParams;
var
  I: Integer;
  S: String;
begin
  if Parsed then Exit;
  Parsed := True;
  for I := 1 to ParamCount do
  begin
    S := ParamStr(I);
    if SameText(Copy(S, 1, 8), '/dhlink=') then
      TargetWnd := HWND(StrToInt64Def('$' + Copy(S, 9, MaxInt), 0))
    else if FileArg = '' then
      FileArg := S;
  end;
end;

function DhActive: Boolean;
begin
  ParseParams;
  Result := TargetWnd <> 0;
end;

function DhFileParam: String;
begin
  ParseParams;
  Result := FileArg;
end;

function DhIsRepeat(const S: String): Boolean;
// True when the same run is already waiting in the queue: a RELOADRUN of
// the same file (the add-in rewrites one file name, and the waiting one
// reads it only when it runs), or a RUN while a RUN or RELOADRUN waits.
// Keeping it would only repeat the same simulation.
var
  I: Integer;
  Q: String;
begin
  Result := False;
  if SameText(Copy(S, 1, 10), 'RELOADRUN ') then
  begin
    for I := 0 to Link.FQueue.Count - 1 do
      if SameText(Link.FQueue[I], S) then Exit(True);
  end
  else if SameText(Copy(S, 1, 7), 'EXPORT ') then
  begin
    // the waiting EXPORT writes the network as it is when it runs
    for I := 0 to Link.FQueue.Count - 1 do
      if SameText(Link.FQueue[I], S) then Exit(True);
  end
  else if SameText(S, 'RUN') then
  begin
    for I := 0 to Link.FQueue.Count - 1 do
    begin
      Q := Link.FQueue[I];
      if SameText(Q, 'RUN') or SameText(Copy(Q, 1, 10), 'RELOADRUN ') then Exit(True);
    end;
  end;
end;

{ Window procedure put in front of the main form's LCL procedure }

function DhWndProc(Wnd: HWND; Msg: UINT; WParam: WPARAM;
  LParam: LPARAM): LRESULT; stdcall;
var
  CDS: PCopyDataStruct;
  Raw: RawByteString;
begin
  if (Msg = WM_CLOSE) and DhRunning then
  begin
    PendingClose := True;
    Result := 0;
    Exit;
  end;
  if (Msg = WM_COPYDATA) and (Link <> nil) then
  begin
    CDS := PCopyDataStruct(LParam);
    if (CDS <> nil) and (CDS^.dwData = DH_COPYDATA_ID) then
    begin
      SetLength(Raw, CDS^.cbData);
      if CDS^.cbData > 0 then
        Move(CDS^.lpData^, Raw[1], CDS^.cbData);
      SetCodePage(Raw, CP_UTF8, False);
      // strip a trailing #0 and line breaks
      while (Raw <> '') and (Raw[Length(Raw)] in [#0, #10, #13]) do
        SetLength(Raw, Length(Raw) - 1);
      if not DhIsRepeat(String(Raw)) then
      begin
        Link.FQueue.Add(String(Raw));
        Application.QueueAsyncCall(Link.ProcessQueue, 0);
      end;
      Result := 1;
      Exit;
    end;
  end;
  Result := CallWindowProcW(OldProc, Wnd, Msg, WParam, LParam);
end;

{ TDhLink }

constructor TDhLink.Create(ATarget: HWND);
begin
  inherited Create;
  FTarget := ATarget;
  FQueue := TStringList.Create;
end;

destructor TDhLink.Destroy;
begin
  FTimer.Free;
  FRetry.Free;
  FQueue.Free;
  inherited Destroy;
end;

procedure TDhLink.ProcessQueue(Data: PtrInt);
// Commands wait while a simulation runs or a modal window (a dialog,
// the Run Status window ...) is up, so that e.g. RELOAD never runs in
// the middle of a simulation; PING is answered at once.
var
  Cmd: String;
  I: Integer;
begin
  while FQueue.Count > 0 do
  begin
    if DhRunning or (Application.ModalLevel > 0) then
    begin
      for I := FQueue.Count - 1 downto 0 do
        if SameText(FQueue[I], 'PING') then
        begin
          FQueue.Delete(I);
          DhSend('PONG');
        end;
      if FQueue.Count > 0 then FRetry.Enabled := True;
      Exit;
    end;
    Cmd := FQueue[0];
    FQueue.Delete(0);
    if Assigned(FOnCommand) then FOnCommand(Cmd);
  end;
end;

procedure TDhLink.RetryQueue(Sender: TObject);
begin
  FRetry.Enabled := False;
  ProcessQueue(0);
end;

procedure TDhLink.WatchChanged(Sender: TObject);
// CHANGED is sent once each time HasChanged goes from False to True.
begin
  if HasChanged and not FLastChanged then DhSend('CHANGED');
  FLastChanged := HasChanged;
end;

procedure DhStart(MainWnd: HWND; OnCommand: TDhCommandEvent);
begin
  if not DhActive or (Link <> nil) then Exit;
  Link := TDhLink.Create(TargetWnd);
  Link.FMainWnd := MainWnd;
  Link.FOnCommand := OnCommand;
  OldProc := Pointer(GetWindowLongPtrW(MainWnd, GWLP_WNDPROC));
  SetWindowLongPtrW(MainWnd, GWLP_WNDPROC, LONG_PTR(@DhWndProc));
  Link.FLastChanged := HasChanged;
  Link.FTimer := TTimer.Create(nil);
  Link.FTimer.Interval := 250;
  Link.FTimer.OnTimer := Link.WatchChanged;
  Link.FTimer.Enabled := True;
  Link.FRetry := TTimer.Create(nil);
  Link.FRetry.Interval := 200;
  Link.FRetry.Enabled := False;
  Link.FRetry.OnTimer := Link.RetryQueue;
end;

procedure DhSend(const S: String);
var
  CDS: TCopyDataStruct;
  U: UTF8String;
  Res: DWORD_PTR;
begin
  if Link = nil then Exit;
  U := UTF8String(S);
  CDS.dwData := DH_COPYDATA_ID;
  CDS.cbData := Length(U);
  if Length(U) > 0 then CDS.lpData := PAnsiChar(U) else CDS.lpData := nil;
  Res := 0;
  SendMessageTimeoutW(Link.FTarget, WM_COPYDATA, WPARAM(Link.FMainWnd),
    LPARAM(@CDS), SMTO_ABORTIFHUNG, 1000, @Res);
end;

function DhSelText(ObjType, Index: Integer): String;
begin
  if (Index < 0) or (ObjType < JUNCS) or (ObjType > VALVES) or
     (Index >= Network.Lists[ObjType].Count) then
    Result := 'SEL NONE'
  else if ObjType >= PIPES then
    Result := 'SEL LINK ' + GetID(ObjType, Index)
  else
    Result := 'SEL NODE ' + GetID(ObjType, Index);
end;

procedure DhSelected(ObjType, Index: Integer);
var
  S: String;
begin
  if (Link = nil) or (Link.FQuiet > 0) then Exit;
  S := DhSelText(ObjType, Index);
  Link.FCleared := False;
  if S = Link.FLastSel then Exit;
  Link.FLastSel := S;
  DhSend(S);
end;

procedure DhClearSel;
begin
  if Link = nil then Exit;
  DhSelected(-1, -1);
  Link.FCleared := True;
end;

function DhSelCleared: Boolean;
begin
  Result := (Link <> nil) and Link.FCleared;
end;

procedure DhBeginQuiet;
begin
  if Link <> nil then Inc(Link.FQuiet);
end;

procedure DhEndQuiet;
begin
  if (Link <> nil) and (Link.FQuiet > 0) then Dec(Link.FQuiet);
end;

procedure DhSetKnown(const SelText: String);
begin
  if Link = nil then Exit;
  Link.FLastSel := SelText;
  Link.FCleared := False;
end;

procedure DhReportRun(Ok: Boolean; const StatusText: String);
begin
  if Link = nil then Exit;
  DhRunReported := True;
  if Ok then DhSend('RUN ' + TempInputFile + '|' + TempOutputFile)
  else DhSend('RUNFAIL ' + StatusText);
end;

procedure DhChangedReset;
begin
  if Link <> nil then Link.FLastChanged := HasChanged;
end;

function DhTakePendingClose: Boolean;
begin
  Result := PendingClose;
  PendingClose := False;
end;

{ Pinned windows }

var
  PinWnd: array[0..3] of HWND;
  PinOld: array[0..3] of Pointer;
  PinCount: Integer = 0;

function PinIndex(Wnd: HWND): Integer;
var
  I: Integer;
begin
  for I := 0 to PinCount - 1 do
    if PinWnd[I] = Wnd then Exit(I);
  Result := -1;
end;

function DhPinProc(Wnd: HWND; Msg: UINT; WParam: WPARAM;
  LParam: LPARAM): LRESULT; stdcall;
var
  I: Integer;
begin
  I := PinIndex(Wnd);
  if I < 0 then Exit(DefWindowProcW(Wnd, Msg, WParam, LParam));
  // no Move / Size from the window menu (Alt+Space) either
  if (Msg = WM_SYSCOMMAND) and
     (((WParam and $FFF0) = SC_MOVE) or ((WParam and $FFF0) = SC_SIZE)) then
    Exit(0);
  Result := CallWindowProcW(PinOld[I], Wnd, Msg, WParam, LParam);
  // the caption and the sizing borders act as a plain border: a click
  // still activates the window, a drag does nothing
  if Msg = WM_NCHITTEST then
    case Result of
      HTCAPTION, HTLEFT, HTRIGHT, HTTOP, HTTOPLEFT, HTTOPRIGHT,
      HTBOTTOM, HTBOTTOMLEFT, HTBOTTOMRIGHT:
        Result := HTBORDER;
    end;
end;

procedure DhPin(Wnd: HWND);
begin
  if not DhActive or (Wnd = 0) or (PinIndex(Wnd) >= 0) or
     (PinCount > High(PinWnd)) then Exit;
  PinWnd[PinCount] := Wnd;
  PinOld[PinCount] := Pointer(GetWindowLongPtrW(Wnd, GWLP_WNDPROC));
  Inc(PinCount);
  SetWindowLongPtrW(Wnd, GWLP_WNDPROC, LONG_PTR(@DhPinProc));
end;

finalization
  FreeAndNil(Link);

end.
