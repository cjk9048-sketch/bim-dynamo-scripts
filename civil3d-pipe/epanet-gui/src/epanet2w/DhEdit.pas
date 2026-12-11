unit DhEdit;

{-------------------------------------------------------------------}
{   DH link (not part of the original EPANET2W).                    }
{                                                                   }
{   ★[JACK 1211 «최우선은 버벅임 해결 — 즉각적이지 못하면 방식      }
{   자체를 바꿔서라도»] 캐드가 바뀐 것만 보낸다 — 관망을 통째로      }
{   다시 읽지(RELOAD) 않고 그 객체만 더하고 · 고치고 · 지운다.       }
{                                                                   }
{   CAD -> EPANET (한 줄 또는 여러 줄(#10) = 한 묶음):              }
{     ADDJUNC  <id> <x> <y> <elev> [<demand> [<pattern>]]           }
{     ADDPIPE  <id> <n1> <n2> <len> <dia> <rough> <verts>           }
{              [<mloss> [<status>]]                                 }
{     SETPIPE  <id> <n1> <n2> <len> <verts>                         }
{              [<dia> <rough> <mloss> <status>]                     }
{     SETJUNC  <id> <elev> <demand>                                 }
{     (SETPIPE · SETJUNC 의 칸 «*» = 그대로 — 바뀐 칸만 · 검토 1211 M3 ·  }
{      수요 범주가 여럿인 절점의 수요는 거절 — H1)                     }
{     MOVENODE <id> <x> <y>                                         }
{     DELLINK  <id>          DELNODE <id>(붙은 링크가 없어야 함)     }
{     MARK     <new token> [<base token>]                           }
{   verts = «x,y;x,y;…»(시작 절점 쪽부터) · 없으면 «-».             }
{   숫자는 소수점 «.» 고정(로캘 무관).                             }
{                                                                   }
{   묶음은 «모두 아니면 하나도 안»: 먼저 모두 읽고 견줘 보고(이름 · }
{   있고 없음 · 붙은 링크 · 표식) 하나라도 틀리면 아무것도 안 바꾸고 }
{   ADDFAIL <new token|-> <줄> <까닭> 한 줄. 다 되면 ADDOK <줄 수>  }
{   <ms> <token|->. 받은 것은 «사람이 고친 것»이 아니다 — HasChanged }
{   를 되돌려 CHANGED 를 안 보내고 · 고른 것은 이름으로 되살리고 ·   }
{   지도는 바뀐 자리만 다시 그린다.                                 }
{   base 를 주면 지금 관망의 표식([TITLE] 메모의 «DHDOCK …» 줄)이   }
{   그것일 때만 — 캐드가 아는 관망 위에만 바뀐 것을 얹는다.         }
{-------------------------------------------------------------------}

{$mode delphi}

interface

// One batch from the add-in (see above). Answers ADDOK / ADDFAIL.
procedure DhApplyBatch(const Text: String);

// True when the command line (first word) belongs to a batch.
function DhIsEditVerb(const Verb: String): Boolean;

// Token of the open network (the «DHDOCK <token>» note line) or ''.
function DhToken: String;

implementation

uses
  Windows, Classes, SysUtils, Math, contnrs, LazUTF8,
  Uglobals, Uutils, Uinput, Uoutput, Fmain, Fmap, Fbrowser, Fovmap, Fproped,
  DhLink;

const
  TOKEN_HEAD = 'DHDOCK ';

type
  TCmdKind = (ckAddJunc, ckAddPipe, ckSetPipe, ckSetJunc, ckMoveNode,
              ckDelLink, ckDelNode, ckMark);

  TVtx = record
    X, Y: Extended;
  end;

  TCmd = record
    Kind   : TCmdKind;
    ID     : String;
    N1, N2 : String;
    X, Y   : Extended;
    V      : array[0..5] of String;   // value strings as sent (len · dia · …)
    NV     : Integer;                 // how many of V are given
    Verts  : array of TVtx;
    KeepVerts: Boolean;               // SETPIPE 꺾인 점 «*» = 그대로
    Base   : String;                  // MARK: base token ('' = none)
  end;

const
  // ★[검토 1211 M3] SETPIPE · SETJUNC 의 «그 칸은 그대로»(꺾인 점 «-» = 없음과 다름) —
  // 사람이 EPANET 에서 고친 다른 칸을 캐드 값으로 덮지 않게 캐드는 바뀐 칸만 보낸다
  KEEP = '*';

var
  FS: TFormatSettings;

function DhIsEditVerb(const Verb: String): Boolean;
begin
  Result := (Verb = 'ADDJUNC') or (Verb = 'ADDPIPE') or (Verb = 'SETPIPE') or
            (Verb = 'SETJUNC') or (Verb = 'MOVENODE') or (Verb = 'DELLINK') or
            (Verb = 'DELNODE') or (Verb = 'MARK');
end;

function DhToken: String;
var
  I: Integer;
  S: String;
begin
  Result := '';
  for I := 0 to Network.Options.Notes.Count - 1 do
  begin
    S := Trim(Network.Options.Notes[I]);
    if Copy(S, 1, Length(TOKEN_HEAD)) = TOKEN_HEAD then
      Exit(Trim(Copy(S, Length(TOKEN_HEAD) + 1, MaxInt)));
  end;
end;

procedure SetToken(const T: String);
// MARK: the note line «DHDOCK <T>» (replaces the one there · else first
// note line — where the add-in's INP puts it, under the title line).
var
  I: Integer;
begin
  for I := 0 to Network.Options.Notes.Count - 1 do
    if Copy(Trim(Network.Options.Notes[I]), 1, Length(TOKEN_HEAD)) = TOKEN_HEAD then
    begin
      Network.Options.Notes[I] := TOKEN_HEAD + T;
      Exit;
    end;
  Network.Options.Notes.Insert(0, TOKEN_HEAD + T);
end;

function Num(const S: String; out V: Extended): Boolean;
begin
  Result := TryStrToFloat(S, V, FS) and not IsNan(V) and not IsInfinite(V);
end;

function ValidID(const S: String): Boolean;
// INP name: 1..31 bytes (system ANSI — as the INP file), no blank,
// no «;», no quote, no control character.
// ★[재검토 1211 낮음 ③] «*» 한 글자는 SETPIPE · SETJUNC 의 «그대로» 표시라 이름으로 안 받음
// (그 이름의 절점이 있으면 끝 칸이 «그대로»로 읽힘).
var
  I: Integer;
begin
  Result := False;
  if (S = '') or (S = KEEP) or (Length(UTF8ToWinCP(S)) > 31) then Exit;
  for I := 1 to Length(S) do
    if (S[I] <= ' ') or (S[I] = ';') or (S[I] = '"') or (S[I] = #127) then Exit;
  Result := True;
end;

function ParseVerts(const S: String; var C: TCmd): Boolean;
// «x,y;x,y;…» or «-»
var
  Parts, XY: TStringList;
  I, N: Integer;
begin
  Result := False;
  SetLength(C.Verts, 0);
  if S = '-' then Exit(True);
  Parts := TStringList.Create;
  XY := TStringList.Create;
  try
    Parts.StrictDelimiter := True;
    Parts.Delimiter := ';';
    Parts.DelimitedText := S;
    XY.StrictDelimiter := True;
    XY.Delimiter := ',';
    N := 0;
    SetLength(C.Verts, Parts.Count);
    for I := 0 to Parts.Count - 1 do
    begin
      if Trim(Parts[I]) = '' then Continue;
      XY.DelimitedText := Parts[I];
      if (XY.Count <> 2) or not Num(XY[0], C.Verts[N].X)
      or not Num(XY[1], C.Verts[N].Y) then Exit;
      Inc(N);
    end;
    SetLength(C.Verts, N);
    Result := True;
  finally
    XY.Free;
    Parts.Free;
  end;
end;

function ParseLine(const Line: String; out C: TCmd; out Why: String): Boolean;
var
  T: TStringList;
  Verb: String;
  I: Integer;
  D: Extended;

  function Need(Lo, Hi: Integer): Boolean;
  begin
    Result := (T.Count - 1 >= Lo) and (T.Count - 1 <= Hi);
    if not Result then Why := '칸 수 틀림';
  end;

  function NumAt(K: Integer; out V: Extended): Boolean;
  begin
    Result := Num(T[K], V);
    if not Result then Why := '숫자 아님: ' + T[K];
  end;

  function NumTxt(K: Integer): Boolean;
  begin
    Result := Num(T[K], D);
    if not Result then Why := '숫자 아님: ' + T[K];
  end;

  function IdAt(K: Integer; out S: String): Boolean;
  begin
    S := T[K];
    Result := ValidID(S);
    if not Result then Why := '이름 틀림: ' + S;
  end;

  function StatusOk(const S: String): Boolean;
  begin
    Result := SameText(S, 'Open') or SameText(S, 'Closed') or SameText(S, 'CV');
    if not Result then Why := '상태 틀림: ' + S;
  end;

begin
  Result := False;
  Why := '';
  C.Kind := ckMark;
  C.ID := ''; C.N1 := ''; C.N2 := ''; C.X := 0; C.Y := 0; C.NV := 0; C.Base := ''; C.KeepVerts := False;
  SetLength(C.Verts, 0);
  for I := 0 to High(C.V) do C.V[I] := '';
  T := TStringList.Create;
  try
    T.StrictDelimiter := True;
    T.Delimiter := ' ';
    T.DelimitedText := StringReplace(Line, #9, ' ', [rfReplaceAll]);
    for I := T.Count - 1 downto 0 do
      if T[I] = '' then T.Delete(I);
    if T.Count = 0 then begin Why := '빈 줄'; Exit; end;
    Verb := UpperCase(T[0]);
    if Verb = 'ADDJUNC' then
    begin
      C.Kind := ckAddJunc;
      if not Need(4, 6) or not IdAt(1, C.ID) or not NumAt(2, C.X)
      or not NumAt(3, C.Y) or not NumTxt(4) then Exit;
      C.V[0] := T[4];
      C.NV := 1;
      if T.Count > 5 then
      begin
        if not NumTxt(5) then Exit;
        C.V[1] := T[5];
        C.NV := 2;
      end;
      if T.Count > 6 then
      begin
        if not IdAt(6, C.V[2]) then Exit;
        C.NV := 3;
      end;
    end
    else if Verb = 'ADDPIPE' then
    begin
      // ADDPIPE id n1 n2 len dia rough verts [mloss [status]]
      C.Kind := ckAddPipe;
      if not Need(7, 9) or not IdAt(1, C.ID) or not IdAt(2, C.N1)
      or not IdAt(3, C.N2) then Exit;
      for I := 4 to 6 do if not NumTxt(I) then Exit;
      C.V[0] := T[4]; C.V[1] := T[5]; C.V[2] := T[6];
      C.NV := 3;
      if not ParseVerts(T[7], C) then begin Why := '꺾인 점 틀림'; Exit; end;
      if T.Count > 8 then
      begin
        if not NumTxt(8) then Exit;
        C.V[3] := T[8];
        C.NV := 4;
      end;
      if T.Count > 9 then
      begin
        if not StatusOk(T[9]) then Exit;
        C.V[4] := T[9];
        C.NV := 5;
      end;
    end
    else if Verb = 'SETPIPE' then
    begin
      // SETPIPE id n1 n2 len verts [dia rough mloss status]
      C.Kind := ckSetPipe;
      if not ((T.Count - 1 = 5) or (T.Count - 1 = 9)) then
      begin
        Why := '칸 수 틀림';
        Exit;
      end;
      // 칸마다 «*» = 그대로(N1 · N2 = '' · 값 = '*' · 꺾인 점 = KeepVerts)
      if not IdAt(1, C.ID) then Exit;
      if (T[2] <> KEEP) and not IdAt(2, C.N1) then Exit;
      if (T[3] <> KEEP) and not IdAt(3, C.N2) then Exit;
      if (T[4] <> KEEP) and not NumTxt(4) then Exit;
      C.V[0] := T[4];
      C.NV := 1;
      C.KeepVerts := T[5] = KEEP;
      if not C.KeepVerts and not ParseVerts(T[5], C) then begin Why := '꺾인 점 틀림'; Exit; end;
      if T.Count - 1 = 9 then
      begin
        for I := 6 to 8 do if (T[I] <> KEEP) and not NumTxt(I) then Exit;
        if (T[9] <> KEEP) and not StatusOk(T[9]) then Exit;
        for I := 6 to 9 do C.V[I - 5] := T[I];
        C.NV := 5;
      end;
    end
    else if Verb = 'SETJUNC' then
    begin
      C.Kind := ckSetJunc;
      if not Need(3, 3) or not IdAt(1, C.ID) then Exit;
      if (T[2] <> KEEP) and not NumTxt(2) then Exit;
      if (T[3] <> KEEP) and not NumTxt(3) then Exit;
      C.V[0] := T[2]; C.V[1] := T[3];
      C.NV := 2;
    end
    else if Verb = 'MOVENODE' then
    begin
      C.Kind := ckMoveNode;
      if not Need(3, 3) or not IdAt(1, C.ID) or not NumAt(2, C.X)
      or not NumAt(3, C.Y) then Exit;
    end
    else if Verb = 'DELLINK' then
    begin
      C.Kind := ckDelLink;
      if not Need(1, 1) or not IdAt(1, C.ID) then Exit;
    end
    else if Verb = 'DELNODE' then
    begin
      C.Kind := ckDelNode;
      if not Need(1, 1) or not IdAt(1, C.ID) then Exit;
    end
    else if Verb = 'MARK' then
    begin
      C.Kind := ckMark;
      if not Need(1, 2) or not IdAt(1, C.ID) then Exit;
      if T.Count > 2 then C.Base := T[2];
    end
    else
    begin
      Why := '모르는 명령: ' + Verb;
      Exit;
    end;
    Result := Why = '';
  finally
    T.Free;
  end;
end;

{ ---- simulation of the batch (nothing changes until all lines pass) ---- }

// 이름 찾기는 묶음마다 한 번 만든 해시(대문자 이름 → 객체)로 — Network.Lists 의
// IndexOf 는 줄줄이 견줘(관 8천 개 · 링크마다 찾으면 수 초) 쓰지 않는다.
// 이름 견주기는 원본 목록처럼 대소문자 무관(TStringList 처음 값).

type
  TSim = class
    NodeH, LinkH: TFPHashList;   // UPPER(id) -> TNode / TLink in the network now
    Nodes: TStringList;          // overlay: id -> Objects = state (0 deleted, else type+1)
    Links: TStringList;
    Ends : TStringList;          // link id -> Objects = index into EndA · EndB (added or changed here)
    EndA, EndB: array of String;
    AddedN, AddedL: TFPHashList; // UPPER(id) -> TNode / TLink added while applying
    constructor Create;
    destructor Destroy; override;
    function NetNode(const ID: String): TNode;
    function NetLink(const ID: String): TLink;
    function NodeType(const ID: String): Integer;   // -1 = none
    function LinkType(const ID: String): Integer;   // -1 = none
    procedure SetNode(const ID: String; T: Integer);
    procedure SetLink(const ID: String; T: Integer);
    procedure SetEnds(const ID, A, B: String);
    function Attached(const NodeID: String): String; // a link still on it
    procedure EndsOf(const ID: String; out A, B: String); // ends now (this batch or the network)
  end;

function Key(const ID: String): ShortString;
begin
  Result := ShortString(UpperCase(ID));
end;

function NodeTypeOf(N: TNode): Integer;
begin
  if N is TJunc then Result := JUNCS
  else if Network.Lists[RESERVS].IndexOfObject(N) >= 0 then Result := RESERVS
  else Result := TANKS;
end;

function LinkTypeOf(L: TLink): Integer;
var
  T: Integer;
begin
  for T := PIPES to VALVES do
    if Network.Lists[T].IndexOfObject(L) >= 0 then Exit(T);
  Result := -1;
end;

constructor TSim.Create;
var
  T, J: Integer;
begin
  inherited Create;
  NodeH := TFPHashList.Create;
  LinkH := TFPHashList.Create;
  AddedN := TFPHashList.Create;
  AddedL := TFPHashList.Create;
  for T := JUNCS to TANKS do
    for J := 0 to Network.Lists[T].Count - 1 do
      NodeH.Add(Key(Network.Lists[T][J]), Network.Lists[T].Objects[J]);
  for T := PIPES to VALVES do
    for J := 0 to Network.Lists[T].Count - 1 do
      LinkH.Add(Key(Network.Lists[T][J]), Network.Lists[T].Objects[J]);
  Nodes := TStringList.Create;
  Links := TStringList.Create;
  Ends := TStringList.Create;
  Nodes.Sorted := True;
  Links.Sorted := True;
  Ends.Sorted := True;
  SetLength(EndA, 0);
  SetLength(EndB, 0);
end;

destructor TSim.Destroy;
begin
  Ends.Free;
  Links.Free;
  Nodes.Free;
  AddedL.Free;
  AddedN.Free;
  LinkH.Free;
  NodeH.Free;
  inherited Destroy;
end;

function TSim.NetNode(const ID: String): TNode;
begin
  Result := TNode(NodeH.Find(Key(ID)));
end;

function TSim.NetLink(const ID: String): TLink;
begin
  Result := TLink(LinkH.Find(Key(ID)));
end;

function TSim.NodeType(const ID: String): Integer;
var
  I: Integer;
  N: TNode;
begin
  if Nodes.Find(ID, I) then Exit(PtrInt(Nodes.Objects[I]) - 1);
  N := NetNode(ID);
  if N = nil then Result := -1 else Result := NodeTypeOf(N);
end;

function TSim.LinkType(const ID: String): Integer;
var
  I: Integer;
  L: TLink;
begin
  if Links.Find(ID, I) then Exit(PtrInt(Links.Objects[I]) - 1);
  L := NetLink(ID);
  if L = nil then Result := -1 else Result := LinkTypeOf(L);
end;

procedure TSim.SetNode(const ID: String; T: Integer);
var
  I: Integer;
begin
  if Nodes.Find(ID, I) then Nodes.Objects[I] := TObject(PtrInt(T + 1))
  else Nodes.AddObject(ID, TObject(PtrInt(T + 1)));
end;

procedure TSim.SetLink(const ID: String; T: Integer);
var
  I: Integer;
begin
  if Links.Find(ID, I) then Links.Objects[I] := TObject(PtrInt(T + 1))
  else Links.AddObject(ID, TObject(PtrInt(T + 1)));
end;

procedure TSim.SetEnds(const ID, A, B: String);
var
  I, K: Integer;
begin
  if Ends.Find(ID, I) then K := PtrInt(Ends.Objects[I])
  else
  begin
    K := Length(EndA);
    SetLength(EndA, K + 1);
    SetLength(EndB, K + 1);
    Ends.AddObject(ID, TObject(PtrInt(K)));
  end;
  EndA[K] := A;
  EndB[K] := B;
end;

function TSim.Attached(const NodeID: String): String;
// A link that would still touch the node: links of the network (with
// their ends as changed in this batch) and links added in this batch.
var
  T, J, P, K: Integer;
  ID: String;
  aLink: TLink;
  aNode: TNode;
begin
  Result := '';
  aNode := NetNode(NodeID);
  if aNode <> nil then
    for T := PIPES to VALVES do
      for J := 0 to Network.Lists[T].Count - 1 do
      begin
        aLink := Link(T, J);
        if (aLink.Node1 <> aNode) and (aLink.Node2 <> aNode) then Continue;
        ID := Network.Lists[T][J];
        if Ends.Find(ID, P) then Continue;                   // ends changed here — below
        if Links.Find(ID, P) and (PtrInt(Links.Objects[P]) = 0) then Continue;   // deleted here
        Exit(ID);
      end;
  for P := 0 to Ends.Count - 1 do
  begin
    ID := Ends[P];
    K := PtrInt(Ends.Objects[P]);
    if LinkType(ID) < 0 then Continue;
    if SameText(EndA[K], NodeID) or SameText(EndB[K], NodeID) then Exit(ID);
  end;
end;

procedure TSim.EndsOf(const ID: String; out A, B: String);
var
  P: Integer;
  L: TLink;
begin
  A := ''; B := '';
  if Ends.Find(ID, P) then
  begin
    A := EndA[PtrInt(Ends.Objects[P])];
    B := EndB[PtrInt(Ends.Objects[P])];
    Exit;
  end;
  L := NetLink(ID);
  if L = nil then Exit;
  A := String(L.Node1.ID);
  B := String(L.Node2.ID);
end;

function Check(Sim: TSim; const Cmds: array of TCmd; out Line: Integer; out Why: String): Boolean;
var
  I, T: Integer;
  L, A, B, J2: String;
  J: TNode;
begin
  Result := False;
  Line := 0;
  Why := '';
  for I := 0 to High(Cmds) do
  begin
    Line := I + 1;
    with Cmds[I] do
      case Kind of
        ckAddJunc:
          begin
            if Sim.NodeType(ID) >= 0 then begin Why := '절점 이름 있음: ' + ID; Exit; end;
            Sim.SetNode(ID, JUNCS);
          end;
        ckAddPipe, ckSetPipe:
          begin
            T := Sim.LinkType(ID);
            if (Kind = ckAddPipe) and (T >= 0) then begin Why := '링크 이름 있음: ' + ID; Exit; end;
            if (Kind = ckSetPipe) and (T <> PIPES) then begin Why := '관 없음: ' + ID; Exit; end;
            // «*» 끝 = 지금 끝(이 묶음에서 바뀐 것 · 아니면 관망의 것)
            A := N1; B := N2;
            if (A = '') or (B = '') then
            begin
              Sim.EndsOf(ID, L, J2);
              if A = '' then A := L;
              if B = '' then B := J2;
            end;
            if Sim.NodeType(A) < 0 then begin Why := '절점 없음: ' + A; Exit; end;
            if Sim.NodeType(B) < 0 then begin Why := '절점 없음: ' + B; Exit; end;
            if SameText(A, B) then begin Why := '양 끝이 같음: ' + ID; Exit; end;
            Sim.SetLink(ID, PIPES);
            Sim.SetEnds(ID, A, B);
          end;
        ckSetJunc:
          begin
            if Sim.NodeType(ID) <> JUNCS then begin Why := '절점 없음: ' + ID; Exit; end;
            // ★[검토 1211 H1] 수요 범주가 둘 이상 — 수요 칸은 첫 범주라 합을 넣으면 «합 + 나머지»로 불어남 → 수요는 안 받음(표고만은 됨)
            J := Sim.NetNode(ID);
            if (V[1] <> KEEP) and (J is TJunc) and (TJunc(J).Demands.Count > 1) then
            begin
              Why := '수요 범주 여럿: ' + ID;
              Exit;
            end;
          end;
        ckMoveNode:
          if Sim.NodeType(ID) < 0 then begin Why := '절점 없음: ' + ID; Exit; end;
        ckDelLink:
          begin
            if Sim.LinkType(ID) < 0 then begin Why := '링크 없음: ' + ID; Exit; end;
            Sim.SetLink(ID, -1);
          end;
        ckDelNode:
          begin
            if Sim.NodeType(ID) < 0 then begin Why := '절점 없음: ' + ID; Exit; end;
            L := Sim.Attached(ID);
            if L <> '' then begin Why := '절점에 링크가 붙어 있음: ' + ID + ' — ' + L; Exit; end;
            Sim.SetNode(ID, -1);
          end;
        ckMark:
          if (Base <> '') and (Base <> DhToken) then
          begin
            Why := '표식 다름(지금 ' + DhToken + ')';
            Exit;
          end;
      end;
  end;
  Result := True;
end;

{ ---- applying (after Check) ---- }

var
  Dirty: TRect;
  HasDirty: Boolean;

procedure AddDirty(R: TRect);
begin
  if IsRectEmpty(R) then Exit;
  if HasDirty then UnionRect(Dirty, Dirty, R) else Dirty := R;
  HasDirty := True;
end;

procedure SetVerts(aLink: TLink; const Verts: array of TVtx);
var
  V: PVertex;
  I: Integer;
begin
  while aLink.Vlist <> nil do
  begin
    V := aLink.Vlist;
    aLink.Vlist := V^.Next;
    Dispose(V);
  end;
  // the list starts at Node1's side: build it from the end
  for I := High(Verts) downto 0 do
  begin
    New(V);
    V^.X := Verts[I].X;
    V^.Y := Verts[I].Y;
    V^.Next := aLink.Vlist;
    aLink.Vlist := V;
  end;
end;

function NodeOf(Sim: TSim; const ID: String): TNode;
begin
  Result := TNode(Sim.AddedN.Find(Key(ID)));
  if Result = nil then Result := Sim.NetNode(ID);
end;

function LinkOf(Sim: TSim; const ID: String): TLink;
begin
  Result := TLink(Sim.AddedL.Find(Key(ID)));
  if Result = nil then Result := Sim.NetLink(ID);
end;

procedure ApplyOne(Sim: TSim; const C: TCmd);
var
  aJunc: TJunc;
  aLink: TLink;
  aNode: TNode;
  T, K: Integer;
begin
  case C.Kind of
    ckAddJunc:
      begin
        aJunc := TJunc.Create;
        aJunc.X := C.X;
        aJunc.Y := C.Y;
        aJunc.Zindex := -1;
        Uutils.CopyStringArray(DefProp[JUNCS].Data, aJunc.Data);
        aJunc.Data[JUNC_ELEV_INDEX] := C.V[0];
        if C.NV >= 2 then aJunc.Data[JUNC_DEMAND_INDEX] := C.V[1];
        if C.NV >= 3 then aJunc.Data[JUNC_PATTERN_INDEX] := C.V[2]
        else aJunc.Data[JUNC_PATTERN_INDEX] := '';
        Network.Lists[JUNCS].AddObject(C.ID, aJunc);
        K := Network.Lists[JUNCS].Count - 1;
        aJunc.ID := PChar(Network.Lists[JUNCS].Strings[K]);
        if (CurrentNodeVar = NOVIEW)
        or (NodeVariable[CurrentNodeVar].Source = vsOutput)
        then aJunc.ColorIndex := -1
        else Uoutput.SetNodeColor(aJunc, NodeVariable[CurrentNodeVar].SourceIndex[JUNCS]);
        Sim.AddedN.Add(Key(C.ID), aJunc);
        AddDirty(MapForm.Map.GetRect(JUNCS, K));
      end;
    ckAddPipe:
      begin
        aLink := TLink.Create;
        Uutils.CopyStringArray(DefProp[PIPES].Data, aLink.Data);
        aLink.Node1 := NodeOf(Sim, C.N1);
        aLink.Node2 := NodeOf(Sim, C.N2);
        SetVerts(aLink, C.Verts);
        aLink.Data[PIPE_LEN_INDEX] := C.V[0];
        aLink.Data[PIPE_DIAM_INDEX] := C.V[1];
        aLink.Data[PIPE_ROUGH_INDEX] := C.V[2];
        if C.NV >= 4 then aLink.Data[PIPE_MLOSS_INDEX] := C.V[3];
        if C.NV >= 5 then aLink.Data[PIPE_STATUS_INDEX] := C.V[4];
        aLink.Zindex := -1;
        Network.Lists[PIPES].AddObject(C.ID, aLink);
        K := Network.Lists[PIPES].Count - 1;
        if (CurrentLinkVar = NOVIEW)
        or (LinkVariable[CurrentLinkVar].Source = vsOutput)
        then aLink.ColorIndex := -1
        else Uoutput.SetLinkColor(aLink, LinkVariable[CurrentLinkVar].SourceIndex[PIPES]);
        Sim.AddedL.Add(Key(C.ID), aLink);
        AddDirty(MapForm.Map.GetRect(PIPES, K));
      end;
    ckSetPipe:
      begin
        aLink := LinkOf(Sim, C.ID);
        K := Network.Lists[PIPES].IndexOfObject(aLink);
        AddDirty(MapForm.Map.GetRect(PIPES, K));
        // «*» 칸은 그대로(사람이 EPANET 에서 고친 다른 칸을 안 덮음)
        if C.N1 <> '' then aLink.Node1 := NodeOf(Sim, C.N1);
        if C.N2 <> '' then aLink.Node2 := NodeOf(Sim, C.N2);
        if not C.KeepVerts then SetVerts(aLink, C.Verts);
        if C.V[0] <> KEEP then aLink.Data[PIPE_LEN_INDEX] := C.V[0];
        if C.NV >= 5 then
        begin
          if C.V[1] <> KEEP then aLink.Data[PIPE_DIAM_INDEX] := C.V[1];
          if C.V[2] <> KEEP then aLink.Data[PIPE_ROUGH_INDEX] := C.V[2];
          if C.V[3] <> KEEP then aLink.Data[PIPE_MLOSS_INDEX] := C.V[3];
          if C.V[4] <> KEEP then aLink.Data[PIPE_STATUS_INDEX] := C.V[4];
        end;
        if (CurrentLinkVar <> NOVIEW)
        and (LinkVariable[CurrentLinkVar].Source <> vsOutput) then
          Uoutput.SetLinkColor(aLink, LinkVariable[CurrentLinkVar].SourceIndex[PIPES]);
        AddDirty(MapForm.Map.GetRect(PIPES, K));
      end;
    ckSetJunc:
      begin
        aNode := NodeOf(Sim, C.ID);
        K := Network.Lists[JUNCS].IndexOfObject(aNode);
        if C.V[0] <> KEEP then aNode.Data[JUNC_ELEV_INDEX] := C.V[0];
        if C.V[1] <> KEEP then
        begin
          aNode.Data[JUNC_DEMAND_INDEX] := C.V[1];
          Uinput.UpdateDemandList(K);      // 범주 하나뿐이면 그대로(여럿은 Check 가 거절)
        end;
        if (CurrentNodeVar <> NOVIEW)
        and (NodeVariable[CurrentNodeVar].Source <> vsOutput) then
        begin
          Uoutput.SetNodeColor(aNode, NodeVariable[CurrentNodeVar].SourceIndex[JUNCS]);
          AddDirty(MapForm.Map.GetRect(JUNCS, K));
        end;
      end;
    ckMoveNode:
      begin
        aNode := NodeOf(Sim, C.ID);
        T := NodeTypeOf(aNode);
        K := Network.Lists[T].IndexOfObject(aNode);
        AddDirty(MapForm.Map.GetAdjacencyRect(T, K, False));
        aNode.X := C.X;
        aNode.Y := C.Y;
        AddDirty(MapForm.Map.GetAdjacencyRect(T, K, False));
      end;
    ckDelLink:
      begin
        aLink := LinkOf(Sim, C.ID);
        T := LinkTypeOf(aLink);
        K := Network.Lists[T].IndexOfObject(aLink);
        AddDirty(MapForm.Map.GetRect(T, K));
        Uinput.DeleteLabelMeter(NETLINKS, C.ID);
        if Sim.AddedL.Find(Key(C.ID)) <> nil then Sim.AddedL.Remove(aLink);
        DeleteNetworkObject(T, K);
      end;
    ckDelNode:
      begin
        aNode := NodeOf(Sim, C.ID);
        T := NodeTypeOf(aNode);
        K := Network.Lists[T].IndexOfObject(aNode);
        AddDirty(MapForm.Map.GetRect(T, K));
        Uinput.DeleteLabelAnchor(aNode);
        Uinput.DeleteLabelMeter(NETNODES, C.ID);
        if Sim.AddedN.Find(Key(C.ID)) <> nil then Sim.AddedN.Remove(aNode);
        DeleteNetworkObject(T, K);
      end;
    ckMark:
      SetToken(C.ID);
  end;
end;

procedure DhApplyBatch(const Text: String);
var
  Lines: TStringList;
  Cmds: array of TCmd;
  Sim: TSim;
  I, N, Line, OldList, OldItem, Idx, VxType, VxIdx: Integer;
  Why, NewTok, OldID, VxID, S: String;
  Structural, Changed, WasChanged, Cleared, Bad: Boolean;
  T0: QWord;
  R: TRect;
begin
  T0 := GetTickCount64;
  Lines := TStringList.Create;
  try
    Lines.Text := StringReplace(Text, #13, '', [rfReplaceAll]);
    SetLength(Cmds, Lines.Count);
    N := 0;
    NewTok := '-';
    // the token of the answer is the batch's MARK (if any) — known before parsing fails
    for I := 0 to Lines.Count - 1 do
    begin
      S := Trim(Lines[I]);
      if SameText(Copy(S, 1, 5), 'MARK ') then
      begin
        S := Trim(Copy(S, 6, MaxInt));
        if Pos(' ', S) > 0 then S := Copy(S, 1, Pos(' ', S) - 1);
        if ValidID(S) then NewTok := S;
      end;
    end;
    for I := 0 to Lines.Count - 1 do
    begin
      S := Trim(Lines[I]);
      if S = '' then Continue;
      if not ParseLine(S, Cmds[N], Why) then
      begin
        DhLink.DhSend('ADDFAIL ' + NewTok + ' ' + IntToStr(I + 1) + ' ' + Why);
        Exit;
      end;
      Inc(N);
    end;
  finally
    Lines.Free;
  end;
  SetLength(Cmds, N);
  if N = 0 then Exit;

  Sim := TSim.Create;
  try
    if not Check(Sim, Cmds, Line, Why) then
    begin
      DhLink.DhSend('ADDFAIL ' + NewTok + ' ' + IntToStr(Line) + ' ' + Why);
      Exit;
    end;

    Structural := False;
    Changed := False;
    for I := 0 to N - 1 do
    begin
      if Cmds[I].Kind in [ckSetPipe, ckDelLink, ckDelNode] then Structural := True;
      if Cmds[I].Kind <> ckMark then Changed := True;
    end;

    // 속성 창에 치던 값(Enter 전)은 사람이 고친 것 — 먼저 확정(RELOAD 와 같게 · 틀린 값이면
    // 그대로 둠). 이것이 HasChanged 를 켜면 그 고침은 아래에서 되돌리지 않는다.
    if Changed and PropEditForm.Visible then
    begin
      PropEditForm.Editor.Quiet := True;
      Uutils.DhQuietErrors := True;
      try
        Bad := not PropEditForm.Editor.IsValid;
      finally
        PropEditForm.Editor.Quiet := False;
        Uutils.DhQuietErrors := False;
      end;
      if Bad then MapForm.DhShowNote('속성 창 값이 틀림 — 캐드 고침은 넣음');
    end;

    WasChanged := HasChanged;
    OldList := CurrentList;
    OldID := '';
    OldItem := -1;
    if (OldList >= JUNCS) and (OldList <= CURVES) then
    begin
      OldItem := CurrentItem[OldList];
      if (OldItem >= 0) and (OldItem < Network.Lists[OldList].Count) then
        OldID := GetID(OldList, OldItem);
    end;
    Cleared := DhLink.DhSelCleared;
    VxID := '';
    VxType := -1;
    VxIdx := -1;
    if Structural then VxID := MapForm.DhVertexKeep(VxType, VxIdx);
    HasDirty := False;

    DhLink.DhBeginQuiet;
    try
      try
        // 꺾인 점 고치기 중이면 끝냄(고른 꺾인 점이 이 묶음이 바꿀 링크를 가리킬 수 있음) — 뒤에서 되살림
        if VxID <> '' then MapForm.ChangeHiliteObject(-1, -1);
        MapForm.HiliteOff;
        for I := 0 to N - 1 do ApplyOne(Sim, Cmds[I]);
      except
        on E: Exception do
        begin
          // 반쯤 바뀜 — 캐드가 아는 어느 관망과도 다름: 표식을 지워(받기 · 해석 결과가
          // «다른 관망»으로 걸러짐) 캐드가 통째로 다시 보내게
          SetToken('-');
          if (CurrentList >= JUNCS) and (CurrentList <= VALVES) then
            BrowserForm.ItemListBox.Count := Network.Lists[CurrentList].Count;
          MapForm.RedrawMap;
          HasChanged := WasChanged;
          DhLink.DhExportForget;
          DhLink.DhSend('ADDFAIL ' + NewTok + ' 0 예외: ' + E.Message);
          Exit;
        end;
      end;

      // Browser 목록 · 고른 것(이름으로 되살림 — 지운 링크 · 절점 뒤로 차례가 당겨짐)
      if (CurrentList >= JUNCS) and (CurrentList <= VALVES) then
      begin
        BrowserForm.ItemListBox.Count := Network.Lists[CurrentList].Count;
        BrowserForm.ItemListBox.Refresh;
      end;
      if Structural and (OldList >= JUNCS) and (OldList <= VALVES) then
      begin
        Idx := -1;
        if OldID <> '' then Idx := Network.Lists[OldList].IndexOf(OldID);
        if Idx < 0 then Idx := Min(OldItem, Network.Lists[OldList].Count - 1);
        BrowserForm.UpdateBrowser(OldList, Idx);
        if Cleared then MapForm.ChangeHiliteObject(-1, -1);
      end;

      // 바뀐 자리만 다시 그림(지도 창 밖은 잘라 냄)
      if HasDirty then
      begin
        R := Dirty;
        if IntersectRect(R, R, MapForm.Map.Window.MapRect) then
          MapForm.InvalidateMap(R);
      end;
      MapForm.HiliteOn;
      if Changed then OVMapForm.NeedsUpdating := True;
    finally
      DhLink.DhEndQuiet;
    end;
    if VxID <> '' then MapForm.DhVertexResume(VxType, VxID, VxIdx);
  finally
    Sim.Free;
  end;

  // 사람이 고친 것이 아님 — CHANGED 를 안 보냄(감시 타이머가 보는 HasChanged 를 되돌림).
  // 해석 결과는 낡음(원본에서 고칠 때처럼 상태 아이콘만).
  HasChanged := WasChanged;
  if Changed then
  begin
    DhLink.DhExportForget;      // 마지막 EXPORT 파일은 이제 지금 관망이 아님
    if RunFlag and not UpdateFlag then
    begin
      UpdateFlag := True;
      MainForm.RunStatusBox.Refresh;
    end;
  end;
  DhLink.DhSend('ADDOK ' + IntToStr(N) + ' ' + IntToStr(GetTickCount64 - T0) + ' ' + NewTok);
  // ★[검토 1211 H2] 캐드로 아직 안 간 사람 고침이 남았으면 CHANGED 를 다시 — 전에는 캐드의 다음 RELOAD 가 «고친 것 남음»으로
  // 거절되며(RELOADNO + CHANGED) 잃은 CHANGED 를 되살렸는데 묶음은 늘 받아들여져 되살릴 길이 없었다(캐드는 EXPORT 로 받아 감)
  // ★[재검토 1211 낮음 ②] 못 받으면 «아직 못 보냄»으로 두고 감시 타이머가 2초마다 다시(DhChangedAgain)
  if DhLink.DhDirty then DhLink.DhChangedAgain;
end;

initialization
  FS := DefaultFormatSettings;
  FS.DecimalSeparator := '.';
  FS.ThousandSeparator := #0;

end.
