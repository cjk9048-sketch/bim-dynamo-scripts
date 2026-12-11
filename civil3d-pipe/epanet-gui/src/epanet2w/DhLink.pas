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
{   EPANET -> CAD : HELLO <main window>,                            }
{                   CAPS RELOADRUN EXPORT PIN TIME RELOADNO,        }
{                   SEL LINK|NODE <ID>, SEL NONE,                   }
{                   RUN <inp>|<out>, RUNFAIL <status>,              }
{                   CHANGED, EXPORTED <inp>, EXPORTFAIL <why>,      }
{                   ADDON PUMP|VALVE <x> <y> <gap> <pipe ID>,       }
{                   ADDON JUNC <x> <y> 0 <pipe ID>,                 }
{                   ADDON RES|TANK <x> <y> 0 <junction ID>,         }
{                   TIME <k> (사람이 바꿈 — DhTimeChanged),            }
{                   RELOADNO (마지막 EXPORT 뒤 고친 것이 있어 RELOAD ·  }
{                   RELOADRUN 을 안 함 — 곧 CHANGED),                }
{                   PONG, BYE,                                      }
{                   ADDOK <n> <ms> <token>, ADDFAIL <token> <줄> <까닭> }
{                   (바뀐 것만 넣기 묶음의 답 — DhEdit.pas · CAPS ADD) }
{   CAD -> EPANET : SELECT LINK|NODE <ID>, RELOAD <inp>, RUN,       }
{                   RELOADRUN <inp>, EXPORT <inp>, ARRANGE, PING,   }
{                   PIN 0|1 (지도 · 브라우저 고정 풂 | 고정 — 기본 고정) }
{                   TIME <k> (k = 보고 시각 차례 CurrentPeriod · 양쪽 같음) }
{                   ADDJUNC · ADDPIPE · SETPIPE · SETJUNC · MOVENODE ·   }
{                   DELLINK · DELNODE · MARK — 한 줄 또는 여러 줄(#10)이  }
{                   한 묶음(모두 아니면 하나도 안 · DhEdit.pas)          }
{                   (executed by TMainForm.DhCommand)               }
{                                                                   }
{   A received message is only copied and queued; the window        }
{   procedure answers 1 at once and the command runs afterwards,    }
{   so the sender (which waits at most 1 s) is never held up.       }
{   Commands (but PING) wait while a run, a modal window or a map   }
{   gesture (drag, link drawing, fence, zoom box, pan) goes on.     }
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

  // ★[DH 0.71 검토] 지도에서 손짓 중인가(끌기 · 꺾인 점 끌기 · 관 그리기 · 영역 ·
  // 확대 네모 · 화면 이동 — TMapForm.DhBusy, Fmain 이 걸어 둠). 그동안 캐드 명령
  // (PING 빼고)은 놓을 때까지 기다리고(모달 창 때처럼) CHANGED 도 놓은 뒤 한 번 —
  // 끄는 도중 CHANGED → 캐드 EXPORT · RELOAD 가 끼어들어 끌기가 끊기던 것.
  DhMapBusy: function: Boolean of object = nil;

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

// HasChanged was just reset (RELOAD, EXPORT): the next change sends
// CHANGED, and nothing is left that the CAD has not got (DhDirty).
procedure DhChangedReset;

// ★[DH 0.71 RELOADNO] 마지막 EXPORT(또는 다시 읽기) 뒤에 고친 것이 있는가 — 아직
// 캐드로 안 간 고침. HasChanged 만으로는 모자람(File › Save 가 끔) → 감시 타이머가
// 본 HasChanged 도 EXPORT · 다시 읽기 때까지 기억.
function DhDirty: Boolean;

// RELOAD · RELOADRUN 을 하지 않을 때(DhDirty): RELOADNO 다음 곧 CHANGED(캐드가
// EXPORT 로 고친 것을 받아 간 뒤 다시 보냄).
procedure DhReloadRefused;

// ★[재검토 1211 중간] CHANGED 를 지금 보냄 — 캐드가 못 받으면 «아직 못 보냄»으로 두고 감시
// 타이머가 2초마다 다시(고친 것이 캐드로 다 갈 때까지 · 포기 안 함). 묶음 끝 · 저장 · 다시 읽기 거절이 부름.
procedure DhChangedAgain;

// ★[DH 0.71.2 I1] RELOAD · RELOADRUN 을 미룸: 속성 창에 틀린 값이 남아 있고 캐드로 안 간
// 고침은 없을 때 — RELOADNO 를 보내면 캐드가 EXPORT 로 받고(받을 것 없음) 다시 보내 또
// 거절 … 이 값을 고칠 때까지 되풀이됐음. 그 명령을 줄 맨 앞에 다시 두고 1.5초 뒤 다시 봄
// (그동안 다른 캐드 명령도 줄에서 기다림 · PING 은 곧 답). 값을 고치면(확정 = 고침)
// RELOADNO 로, 창을 닫거나 값을 되돌리면 다시 읽기로 이어짐.
// ★[검토 1207 M5] 한도: 잇달아 20번(약 30초) 미뤘으면 False — 부르는 쪽이 RELOADNO 로 넘겨
// 줄을 풂(틀린 값을 둔 채 사람이 자리를 뜨면 뒤에 선 RUN · SELECT · TIME 이 끝없이 기다렸음).
function DhDefer(const Cmd: String): Boolean;
// 미루지 않고 처리함(다시 읽음 · 거절) — 잇달아 미룬 수를 0 으로.
procedure DhDeferDone;

// ★[DH 0.71b 검토 F2] File › Save 가 HasChanged 를 끄기 바로 앞(TMainForm.SaveFile):
// 감시 타이머(0.25초)가 아직 못 본 고침(고치고 곧바로 저장)도 «캐드로 안 감»(DhDirty)에
// 남기고 CHANGED 를 아직 안 보냈으면 보냄 — 전: 다음 RELOAD 가 그 고침을 말없이 지움.
procedure DhSaving;

// ★[DH 0.71b 검토 F4] 기다리는 캐드 명령(PING 빼고)이 있는가 — 지도 그리기 중 알림용.
function DhWaiting: Boolean;

// ★[DH 0.71b 검토 N1] 같은 EXPORT 를 다시 쓰지 않아도 되는가 — 마지막 EXPORT 뒤 고친 것이
// 없고(DhDirty 아님) 그때 다 쓴 그 경로 파일이 그대로(크기 · 고친 시각)이며 그 뒤 망을 새로
// 열지 않음. 캐드는 EXPORTED 를 받을 때까지 같은 EXPORT 를 다시 부탁하므로(H1) 쓰는 중이거나
// 캐드가 읽는 중인 파일을 또 쓰지 않게(답 EXPORTED 만 다시).
function DhExportSame(const Fname: String): Boolean;
// EXPORT 를 다 쓴 뒤 그 파일을 기억(Gen = 쓰기 시작 때의 DhExportGen — 그사이 잊었으면
// 기억하지 않음) · 쓰기 시작 때 · 망을 새로 열거나 지울 때(ClearAll) 잊음.
procedure DhExportDone(const Fname: String; Gen: Integer);
procedure DhExportForget;
function DhExportGen: Integer;
// ★[DH 0.71b 검토 Q1] EXPORT 를 끝내 못 씀: 쓰기 앞에 지운 «캐드로 안 간 고침»을 되살림
// (WasDirty) — 그사이 고친 것은 감시가 이미 봄. CHANGED 는 다시 보내지 않음(원래처럼).
procedure DhExportFailed(WasDirty: Boolean);
// ★[DH 0.71b 검토 Q1] EXPORT 가 바꿔 넣기를 기다리며 메시지를 돌리는 동안(On): 캐드 명령은
// 줄에서 기다리고(PING 은 곧 답) · 창 닫기는 끝난 뒤로 미룸 — 그사이 다른 명령이 끼어들면
// (같은 EXPORT · RELOAD …) 쓰던 망 · 파일과 엉킴.
// Changed = 쓰기 앞에 끈 고침 표시(HasChanged) — 기다리는 동안 «보내는 중인 고침»(DhHoldChanged).
procedure DhHoldQueue(On: Boolean; Changed: Boolean = False);
// ★[DH 0.71b 3차 G1] 지금 기다리는 중인가 — 그동안 망을 바꾸는 메뉴(New · Open · 불러오기)는 막음.
function DhHolding: Boolean;
// 기다리는 중이면 닫기를 끝난 뒤로 미루고 True(FormCloseQuery — File › Exit 는 WM_CLOSE 를
// 거치지 않고 Close 를 바로 부름).
function DhHoldClose: Boolean;
// 기다리는 동안 «보내는 중인 고침»이 있는가(SaveFileDlg 가 고친 것으로 봄).
function DhHoldChanged: Boolean;
// ★[DH 0.71b 3차 G1] 닫음: BYE 를 보내고 그 뒤 캐드 명령은 하나도 처리하지 않음(줄도 비움).
procedure DhBye;

// True (once) if a WM_CLOSE was held back during a run.
function DhTakePendingClose: Boolean;

// Pins a window (the Network Map, the Browser) while docked in the
// add-in: the mouse can no longer move or resize it -- its caption and
// borders sit right next to the dock's splitter and were often dragged
// by mistake. Arrange and the program itself still place it.
procedure DhPin(Wnd: HWND);

// ★[JACK 1205 «창 분리»] 통로 명령 PIN 0 | PIN 1. False = 고정 풂: DhPin 이 건
// 창 프로시저는 그대로 두고 아무것도 막지 않음(원본처럼 마우스로 옮기기 · 크기 바꾸기).
// True = 다시 고정(기본 · HELLO 때). 상태는 하나라 뒤에 DhPin 하는 창에도 그대로 들어감.
procedure DhSetPinned(On: Boolean);

// ★[DH 1206 «보고 시각 맞추기»] 사람이 Browser 에서 보고 시각을 바꿈
// (TBrowserForm.TimeListBoxClick — 목록 · 스크롤 막대 · 재생 · 되감기): 0.3초
// 묶어 마지막 값만 TIME <k> 로 보냄(k = CurrentPeriod). DhBeginQuiet 중(캐드가
// 보낸 TIME 을 따르는 중)이면 보내지 않고 기다리던 값도 버림(메아리 막기 ·
// 캐드가 고른 시각을 사람의 앞 값이 뒤집지 않게).
procedure DhTimeChanged(Period: Integer);

// 기다리던 TIME 을 버림 — RELOAD · RUN 앞(그 뒤에 낡은 시각이 가지 않게).
procedure DhTimeCancel;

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
    FDirty: Boolean;      // 마지막 EXPORT · 다시 읽기 뒤 HasChanged 를 본 적 있음
    FLastSel: String;
    FCleared: Boolean;    // Esc 로 고른 것을 풀었고 그 뒤 아무것도 안 고름
    FQuiet: Integer;
    FTimeTimer: TTimer;   // TIME 묶음(0.3초)
    FTimePending: Integer; // 보낼 시각 차례 · -1 = 없음
    FExportPath: String;   // 마지막으로 다 쓴 EXPORT 파일(N1) · '' = 없음
    FExportSize, FExportTime: Int64; // 그 파일의 크기 · 고친 시각(FILETIME)
    FExportGen: Integer;   // DhExportForget 마다 하나씩 늚(Q1)
    FHold: Boolean;        // DhHoldQueue(Q1)
    FHoldChanged: Boolean; // 기다리는 동안 보내는 중인 고침(G1)
    FClosed: Boolean;      // BYE 를 보냄(G1)
    FBadUntil: QWord;      // 미룬 RELOAD 를 다시 볼 때(I1 · GetTickCount64)
    FDeferN: Integer;      // 잇달아 미룬 수(M5)
    FBlockWhy: Boolean;    // 윈도 끄기 미룸 까닭을 걸어 둠(I3)
    FChangedTry: Integer;  // CHANGED 를 캐드가 못 받은(바쁨) 잇단 수(검토 1211 H2)
    FOwed: Boolean;        // CHANGED 를 아직 못 보냄 — 될 때까지 다시(재검토 1211 중간)
    FNextTry: QWord;       // 다음에 다시 보낼 때(GetTickCount64)
    procedure SendOwed;
    procedure ProcessQueue(Data: PtrInt);
    procedure WatchChanged(Sender: TObject);
    procedure RetryQueue(Sender: TObject);
    procedure SendTime(Sender: TObject);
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
  // PIN 1 = 도킹(지도 · 브라우저 고정 · 캐드가 맨 위를 맡음 · 기본) · PIN 0 = 창 분리
  Pinned: Boolean = True;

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
  if (Msg = WM_CLOSE) and (DhRunning or ((Link <> nil) and Link.FHold)) then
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
      if Link.FClosed then
        // BYE 뒤: 받기만 하고 버림
      else if not DhIsRepeat(String(Raw)) then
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

// ★[JACK 1205 «도킹 EPANET 에서 모형 탭으로 넘어갈 때마다 깜박이면서 EPANET 이 끊겨 · 가끔은 아예 안 뜸»]
// 원인: 라자루스(LCL win32)는 앱이 뒤로 갈 때(숨은 앱 창이 받는 WM_ACTIVATEAPP 0)
// 제 창들의 «맨 위»를 스스로 푼다(win32callback.inc DoMsgActivateApp →
// RemoveStayOnTopFlags · 원본 델파이 EPANET 은 안 그럼). 캐드가 맨 위로 걸어 둔
// 도킹 창이 캐드 창 뒤로 내려갔다가 캐드의 따라가기(0.3초에 한 번)가 다시 걸
// 때까지 가려졌다 = 깜박임 · 캐드가 바쁘면 더 오래(안 뜸).
// → 연동 중 · 앞으로 가는 앱이 캐드(통로 상대 프로세스)이고 캐드에 모달 창이
// 없으면, LCL 이 푼 맨 위를 같은 메시지 안에서 바로 되건다(그사이 그림 없음).
// 다른 프로그램으로 가면 원본대로 푼다(다른 프로그램을 가리지 않게).
// 되거는 것은 도킹(Pinned · PIN 1) 때만 — 창 분리(PIN 0)면 캐드는 맨 위를 안 다루고
// EPANET 의 맨 위 폼(속성 창 · 개관 지도 · 찾기 · 질의 · 그래프 · 표 선택)이 캐드 위에,
// 그다음 다른 프로그램 위에까지 남으므로 LCL 원래대로 푼다(검토 실측 0.70).
type
  TTopList = record
    Count: Integer;
    Items: array of HWND;
  end;
  PTopList = ^TTopList;

var
  AppOld: Pointer = nil;    // 숨은 앱 창(Application.Handle)의 LCL 창 처리

// ★[DH 0.71.2 I3] 윈도 끄기를 미룰 때 끄기 화면에 보일 까닭 글(Vista 부터)
function DhShutdownBlockReasonCreate(Wnd: HWND; Reason: PWideChar): BOOL;
  stdcall; external 'user32.dll' name 'ShutdownBlockReasonCreate';
function DhShutdownBlockReasonDestroy(Wnd: HWND): BOOL;
  stdcall; external 'user32.dll' name 'ShutdownBlockReasonDestroy';

const
  DH_THREAD_QUERY_LIMITED_INFORMATION = $0800;

function DhOpenThread(Access: DWORD; Inherit: BOOL; Tid: DWORD): THandle;
  stdcall; external 'kernel32.dll' name 'OpenThread';
function DhGetProcessIdOfThread(Thread: THandle): DWORD;
  stdcall; external 'kernel32.dll' name 'GetProcessIdOfThread';

function ThreadPid(Tid: DWORD): DWORD;
var
  H: THandle;
begin
  Result := 0;
  if Tid = 0 then Exit;
  H := DhOpenThread(DH_THREAD_QUERY_LIMITED_INFORMATION, False, Tid);
  if H = 0 then Exit;
  Result := DhGetProcessIdOfThread(H);
  CloseHandle(H);
end;

function CollectTop(Wnd: HWND; LP: LPARAM): BOOL; stdcall;
// LP = 부른 쪽의 지역 목록(PTopList) — 겹쳐 불려도 서로 안 덮음
var
  L: PTopList;
begin
  L := PTopList(LP);
  if IsWindowVisible(Wnd)
  and ((GetWindowLongPtrW(Wnd, GWL_EXSTYLE) and WS_EX_TOPMOST) <> 0) then
  begin
    if L^.Count >= Length(L^.Items) then
      SetLength(L^.Items, L^.Count*2 + 8);
    L^.Items[L^.Count] := Wnd;
    Inc(L^.Count);
  end;
  Result := True;
end;

function KeepTopFor(Tid: DWORD): Boolean;
var
  Peer: DWORD;
  Fg, Root: HWND;
begin
  Result := False;
  if (TargetWnd = 0) or not Pinned then Exit;
  Peer := 0;
  GetWindowThreadProcessId(TargetWnd, @Peer);
  if (Peer = 0) or (ThreadPid(Tid) <> Peer) then Exit;
  // 캐드의 모달 대화창(캐드 주 창이 잠김)은 가리지 않는다 — 캐드 쪽 따라가기와 같은 규칙.
  // 앞 창이 없음(0: 작업표시줄 · Alt+Tab 처럼 다른 스레드가 일으킨 전환)이면 되걸지 않고
  // 원래대로 풂 — 도킹 중이면 캐드 따라가기가 0.3초 안에 다시 건다.
  Fg := GetForegroundWindow;
  if Fg = 0 then Exit;
  Root := GetAncestor(Fg, GA_ROOTOWNER);
  if (Root <> 0) and not IsWindowEnabled(Root) then Exit;
  Result := True;
end;

function DhAppProc(Wnd: HWND; Msg: UINT; WParam: WPARAM;
  LParam: LPARAM): LRESULT; stdcall;
var
  I: Integer;
  Tops: TTopList;
begin
  if (Msg = WM_ACTIVATEAPP) and (WParam = 0) then
  begin
    Tops.Count := 0;
    Tops.Items := nil;
    if KeepTopFor(DWORD(LParam)) then
      EnumThreadWindows(GetCurrentThreadId, @CollectTop, Windows.LPARAM(@Tops));
    Result := CallWindowProcW(AppOld, Wnd, Msg, WParam, LParam);
    for I := 0 to Tops.Count - 1 do
      if IsWindow(Tops.Items[I])
      and ((GetWindowLongPtrW(Tops.Items[I], GWL_EXSTYLE) and WS_EX_TOPMOST) = 0) then
        SetWindowPos(Tops.Items[I], HWND_TOPMOST, 0, 0, 0, 0,
          SWP_NOMOVE or SWP_NOSIZE or SWP_NOACTIVATE or SWP_NOOWNERZORDER);
    Exit;
  end;
  // ★[DH 0.71b 3차] EXPORT 가 바꿔 넣기를 기다리는 중 윈도 끄기 물음 → «아니오»(미룸 · 길어야
  // 10초) — LCL 은 끄기에 폼을 닫지 않고(BYE 없음) 그대로 끝나 쓰던 EXPORT 가 답 없이 사라짐.
  if (Msg = WM_QUERYENDSESSION) and (Link <> nil) and Link.FHold then
  begin
    // ★[DH 0.71.2 I3] 끄기 화면에 까닭을 보임 — 기다림이 끝나면 지움(DhHoldQueue)
    if not Link.FBlockWhy then
      Link.FBlockWhy := DhShutdownBlockReasonCreate(Link.FMainWnd,
        PWideChar(UnicodeString('EPANET 에서 고친 관망을 캐드로 보내는 중입니다(곧 끝남).')));
    Result := 0;
    Exit;
  end;
  Result := CallWindowProcW(AppOld, Wnd, Msg, WParam, LParam);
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
  FTimeTimer.Free;
  FQueue.Free;
  inherited Destroy;
end;

function MapBusy: Boolean;
begin
  Result := Assigned(DhMapBusy) and DhMapBusy();
end;

procedure TDhLink.ProcessQueue(Data: PtrInt);
// Commands wait while a simulation runs or a modal window (a dialog,
// the Run Status window ...) is up, so that e.g. RELOAD never runs in
// the middle of a simulation; PING is answered at once.
// ★[DH 0.71 검토] 지도 손짓 중(DhMapBusy)에도 같이 기다림 — 끄는 도중 RELOAD 는
// 끌던 것을 지워 놓아도 아무 일 없고 · EXPORT 는 중간 자리를 보내고 · SELECT 는
// 도구를 Select Object 로 바꿔 끌기를 끊음. 놓으면 200ms 안에 차례로.
var
  Cmd: String;
  I: Integer;
begin
  // ★[DH 0.71b 3차 G1] 닫는 중(BYE 뒤 · 끝내는 중)이면 줄을 비우고 아무것도 안 함 — 폼 ·
  // 망을 풀어 가는 중에 EXPORT 가 돌면 Access violation(검토 exp14).
  if FClosed or Application.Terminated then
  begin
    FQueue.Clear;
    Exit;
  end;
  while FQueue.Count > 0 do
  begin
    if DhRunning or (Application.ModalLevel > 0) or MapBusy or FHold
    or (GetTickCount64 < FBadUntil) then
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

procedure TDhLink.SendTime(Sender: TObject);
// ★[DH 0.71 검토] 보낼 때의 시각(CurrentPeriod)을 — 그사이 해석이 시각을 0 으로
// 되돌렸거나 결과가 없어졌으면(RunFlag 거짓 · 시각 목록 꺼짐) 낡은 값을 보내지 않음.
begin
  FTimeTimer.Enabled := False;
  if (FTimePending >= 0) and RunFlag then DhSend('TIME ' + IntToStr(CurrentPeriod));
  FTimePending := -1;
end;

function DhSendOk(const S: String; Wait: DWORD): Boolean; forward;

procedure TDhLink.WatchChanged(Sender: TObject);
// CHANGED is sent once each time HasChanged goes from False to True.
// ★[DH 0.71 검토] 지도 손짓 중(끄는 중 등)이면 놓을 때까지 미룸 — 놓은 뒤 한 번.
// ★[검토 1211 H2 · 재검토 중간] 캐드가 못 받으면(명령 중 1초 넘게 · 5초 넘게 응답 없으면 Windows 가
// «멈춘 창»으로 보고 곧 실패) «아직 못 보냄»(FOwed)을 둔 채 2초마다 다시 — 포기하지 않음(전: 8번 뒤 포기하면
// HasChanged 가 EXPORT 전까지 참이라 그 뒤 고침도 CHANGED 가 안 나가 캐드가 무언가 보낼 때까지 고침이 안 감).
// 고친 것이 캐드로 다 갔으면(EXPORT · 다시 읽기 — DhDirty 꺼짐) 갚을 것도 횟수도 지움.
begin
  if HasChanged then FDirty := True;
  if MapBusy then Exit;
  if HasChanged and not FLastChanged then FOwed := True;
  FLastChanged := HasChanged;
  if not (FDirty or HasChanged) then
  begin
    FOwed := False;
    FChangedTry := 0;
    Exit;
  end;
  if FOwed and (GetTickCount64 >= FNextTry) then SendOwed;
end;

procedure TDhLink.SendOwed;
// 못 보낸 CHANGED 를 한 번 보냄 — 처음은 1초 · 다시 보낼 때는 0.3초만 기다림(EPANET 화면이 덜 멈추게) ·
// 못 받으면 2초 뒤 다시. 캐드 창이 없어졌거나 닫는 중이면 그만.
var
  W: DWORD;
begin
  if FClosed or not IsWindow(FTarget) then
  begin
    FOwed := False;
    FChangedTry := 0;
    Exit;
  end;
  if FChangedTry = 0 then W := 1000 else W := 300;
  if DhSendOk('CHANGED', W) then
  begin
    FOwed := False;
    FChangedTry := 0;
  end
  else
  begin
    Inc(FChangedTry);
    FNextTry := GetTickCount64 + 2000;
  end;
end;

procedure DhChangedAgain;
begin
  if Link = nil then Exit;
  Link.FOwed := True;
  Link.FNextTry := 0;
  Link.SendOwed;
end;

procedure DhStart(MainWnd: HWND; OnCommand: TDhCommandEvent);
begin
  if not DhActive or (Link <> nil) then Exit;
  Link := TDhLink.Create(TargetWnd);
  Link.FMainWnd := MainWnd;
  Link.FOnCommand := OnCommand;
  OldProc := Pointer(GetWindowLongPtrW(MainWnd, GWLP_WNDPROC));
  SetWindowLongPtrW(MainWnd, GWLP_WNDPROC, LONG_PTR(@DhWndProc));
  // 숨은 앱 창도 — 뒤로 갈 때 LCL 이 푼 맨 위를 되걸기(위 DhAppProc)
  if (Application.Handle <> 0) and (HWND(Application.Handle) <> MainWnd) then
  begin
    AppOld := Pointer(GetWindowLongPtrW(HWND(Application.Handle), GWLP_WNDPROC));
    SetWindowLongPtrW(HWND(Application.Handle), GWLP_WNDPROC, LONG_PTR(@DhAppProc));
  end;
  Link.FLastChanged := HasChanged;
  Link.FTimer := TTimer.Create(nil);
  Link.FTimer.Interval := 250;
  Link.FTimer.OnTimer := Link.WatchChanged;
  Link.FTimer.Enabled := True;
  Link.FRetry := TTimer.Create(nil);
  Link.FRetry.Interval := 200;
  Link.FRetry.Enabled := False;
  Link.FRetry.OnTimer := Link.RetryQueue;
  Link.FTimePending := -1;
  Link.FTimeTimer := TTimer.Create(nil);
  Link.FTimeTimer.Interval := 300;
  Link.FTimeTimer.Enabled := False;
  Link.FTimeTimer.OnTimer := Link.SendTime;
end;

function DhSendOk(const S: String; Wait: DWORD): Boolean;
// 보내고 캐드가 받았는가(1 답) — Wait ms 안에 답이 없으면 거짓
var
  CDS: TCopyDataStruct;
  U: UTF8String;
  Res: DWORD_PTR;
begin
  Result := False;
  if Link = nil then Exit;
  // ★[DH 0.71.2 I4] BYE 뒤에는 아무것도 안 보냄(한 곳에서 막음 — BYE 자신은 DhBye 가
  // FClosed 를 켜기 앞에 보냄). 닫는 중에 늦게 온 EXPORTED · CHANGED · SEL 이 가지 않게.
  if Link.FClosed then Exit;
  U := UTF8String(S);
  CDS.dwData := DH_COPYDATA_ID;
  CDS.cbData := Length(U);
  if Length(U) > 0 then CDS.lpData := PAnsiChar(U) else CDS.lpData := nil;
  Res := 0;
  Result := (SendMessageTimeoutW(Link.FTarget, WM_COPYDATA, WPARAM(Link.FMainWnd),
    LPARAM(@CDS), SMTO_ABORTIFHUNG, Wait, @Res) <> 0) and (Res = 1);
end;

procedure DhSend(const S: String);
begin
  DhSendOk(S, 1000);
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
  if Link = nil then Exit;
  Link.FLastChanged := HasChanged;
  Link.FDirty := False;
end;

function DhDirty: Boolean;
begin
  Result := (Link <> nil) and (Link.FDirty or HasChanged);
end;

procedure DhReloadRefused;
begin
  if Link = nil then Exit;
  DhSend('RELOADNO');
  Link.FDirty := True;
  DhChangedAgain;      // 못 받으면 감시 타이머가 2초마다 다시
  Link.FLastChanged := HasChanged;
end;

function DhDefer(const Cmd: String): Boolean;
begin
  Result := False;
  if (Link = nil) or Link.FClosed then Exit;
  Inc(Link.FDeferN);
  if Link.FDeferN > 20 then
  begin
    Link.FDeferN := 0;
    Exit;
  end;
  if Link.FQueue.IndexOf(Cmd) < 0 then Link.FQueue.Insert(0, Cmd);
  Link.FBadUntil := GetTickCount64 + 1500;
  Link.FRetry.Enabled := True;
  Result := True;
end;

procedure DhDeferDone;
begin
  if Link <> nil then Link.FDeferN := 0;
end;

procedure DhSaving;
begin
  if (Link = nil) or not HasChanged then Exit;
  Link.FDirty := True;
  if not Link.FLastChanged then DhChangedAgain;      // 못 받으면 감시 타이머가 2초마다 다시
  Link.FLastChanged := True;
end;

function DhWaiting: Boolean;
var
  I: Integer;
begin
  Result := False;
  if Link = nil then Exit;
  for I := 0 to Link.FQueue.Count - 1 do
    if not SameText(Link.FQueue[I], 'PING') then Exit(True);
end;

function DhFileStamp(const Fname: String; out Size, Time: Int64): Boolean;
var
  W: UnicodeString;
  D: WIN32_FILE_ATTRIBUTE_DATA;
begin
  W := UTF8Decode(Fname);
  Result := GetFileAttributesExW(PWideChar(W), GetFileExInfoStandard, @D);
  if not Result then Exit;
  Size := (Int64(D.nFileSizeHigh) shl 32) or D.nFileSizeLow;
  Time := (Int64(D.ftLastWriteTime.dwHighDateTime) shl 32) or D.ftLastWriteTime.dwLowDateTime;
end;

function DhExportSame(const Fname: String): Boolean;
var
  Size, Time: Int64;
begin
  Result := (Link <> nil) and not DhDirty and (Link.FExportPath <> '')
    and SameText(Link.FExportPath, Fname) and DhFileStamp(Fname, Size, Time)
    and (Size = Link.FExportSize) and (Time = Link.FExportTime);
end;

procedure DhExportDone(const Fname: String; Gen: Integer);
begin
  if (Link = nil) or (Gen <> Link.FExportGen) then Exit;
  if DhFileStamp(Fname, Link.FExportSize, Link.FExportTime) then
    Link.FExportPath := Fname
  else Link.FExportPath := '';
end;

procedure DhExportForget;
begin
  if Link = nil then Exit;
  Link.FExportPath := '';
  Inc(Link.FExportGen);
end;

function DhExportGen: Integer;
begin
  if Link = nil then Result := 0 else Result := Link.FExportGen;
end;

procedure DhExportFailed(WasDirty: Boolean);
begin
  if Link = nil then Exit;
  DhExportForget;
  if WasDirty then Link.FDirty := True;
  Link.FLastChanged := HasChanged;
end;

procedure DhHoldQueue(On: Boolean; Changed: Boolean);
begin
  if Link = nil then Exit;
  Link.FHold := On;
  Link.FHoldChanged := On and Changed;
  if On then Exit;
  if Link.FBlockWhy then
  begin
    DhShutdownBlockReasonDestroy(Link.FMainWnd);
    Link.FBlockWhy := False;
  end;
  if Link.FQueue.Count > 0 then Link.FRetry.Enabled := True;
  if PendingClose and not DhRunning then
  begin
    PendingClose := False;
    PostMessage(Link.FMainWnd, WM_CLOSE, 0, 0);
  end;
end;

function DhHolding: Boolean;
begin
  Result := (Link <> nil) and Link.FHold;
end;

function DhHoldClose: Boolean;
begin
  Result := DhHolding;
  if Result then PendingClose := True;
end;

function DhHoldChanged: Boolean;
begin
  Result := DhHolding and Link.FHoldChanged;
end;

procedure DhBye;
begin
  DhSend('BYE');
  if Link = nil then Exit;
  Link.FClosed := True;
  Link.FQueue.Clear;
end;

function DhTakePendingClose: Boolean;
begin
  Result := PendingClose;
  PendingClose := False;
end;

procedure DhTimeChanged(Period: Integer);
begin
  if Link = nil then Exit;
  if Link.FQuiet > 0 then
  begin
    Link.FTimePending := -1;
    Link.FTimeTimer.Enabled := False;
    Exit;
  end;
  // 첫 바뀜에서 0.3초를 재고 그사이 바뀐 것은 마지막 값만(재생 중에도 0.3초에 한 번)
  Link.FTimePending := Period;
  if not Link.FTimeTimer.Enabled then Link.FTimeTimer.Enabled := True;
end;

procedure DhTimeCancel;
begin
  if Link = nil then Exit;
  Link.FTimePending := -1;
  Link.FTimeTimer.Enabled := False;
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
  // PIN 0(창 분리): 막는 것 없이 원래 창 프로시저로
  if not Pinned then Exit(CallWindowProcW(PinOld[I], Wnd, Msg, WParam, LParam));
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

procedure DhSetPinned(On: Boolean);
begin
  Pinned := On;
end;

finalization
  FreeAndNil(Link);

end.
