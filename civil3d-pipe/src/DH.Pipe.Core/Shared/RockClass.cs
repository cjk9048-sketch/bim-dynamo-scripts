namespace DH.Grading.Core;

/// <summary>
/// 수량 분류 다섯 — 부지정지(DH.Grading.Core 의 QtyTableSpec.cs)에 있는 것과 같은 이름 · 같은 차례.
/// 지층 모델(Strata.cs · StrataInput.cs)을 부지정지에서 «파일 연결»로 가져다 쓰는데, 그 파일들이 이 이름만 찾는다.
/// 번호(0 … 4)는 관로의 암 분류 번호(<see cref="DH.Pipe.Core.Section.Q.RockName"/>)와 같다.
/// </summary>
public enum RockClass
{
    Soil,       // 토사
    Weathered,  // 풍화암
    Soft,       // 연암
    Medium,     // 보통암
    Hard,       // 경암
}
