{ 이진 DFM(리소스 머리말 FF 0A 00 포함 또는 TPF0) -> 글 형식 변환기.
  사용: dfm2txt <입력.dfm> <출력.txt>
  이미 글 형식(object ...)이면 그대로 복사한다. }
program dfm2txt;

{$mode objfpc}{$H+}

uses
  Classes, SysUtils;

var
  InS, OutS: TFileStream;
  Mem: TMemoryStream;
  B: array[0..3] of Byte;
begin
  if ParamCount < 2 then
  begin
    WriteLn('usage: dfm2txt in.dfm out.txt');
    Halt(1);
  end;
  InS := TFileStream.Create(ParamStr(1), fmOpenRead or fmShareDenyNone);
  Mem := TMemoryStream.Create;
  try
    Mem.CopyFrom(InS, 0);
    Mem.Position := 0;
    Mem.Read(B, 4);
    Mem.Position := 0;
    OutS := TFileStream.Create(ParamStr(2), fmCreate);
    try
      if (B[0] = $FF) and (B[1] = $0A) then
        ObjectResourceToText(Mem, OutS)
      else if (B[0] = Ord('T')) and (B[1] = Ord('P')) and (B[2] = Ord('F')) and (B[3] = Ord('0')) then
        ObjectBinaryToText(Mem, OutS)
      else
        OutS.CopyFrom(Mem, 0);
    finally
      OutS.Free;
    end;
  finally
    Mem.Free;
    InS.Free;
  end;
end.
