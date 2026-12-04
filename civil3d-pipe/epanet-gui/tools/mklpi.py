"""Epanet2w.lpr 의 uses 목록으로 Epanet2w.lpi 를 만든다.

사용: python tools/mklpi.py   (epanet-gui 폴더에서)
"""
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
APP = os.path.join(HERE, '..', 'src', 'epanet2w')

COMPS = [
    ('NumEdit', 'NumEdit.pas', None),
    ('OpenDlg', 'OpenDlg.pas', None),
    ('PgSetup', 'PgSetup.pas', None),
    ('PSForm', 'PSForm.pas', 'PageSetupForm'),
    ('VirtList', 'VirtList.pas', None),
    ('XPForm', 'XPForm.pas', 'ProgressForm'),
    ('Xprinter', 'Xprinter.pas', 'PreviewForm'),
    ('LazMetafile', 'LazMetafile.pas', None),
]

TEMPLATE = '''<?xml version="1.0" encoding="UTF-8"?>
<CONFIG>
  <ProjectOptions>
    <Version Value="12"/>
    <General>
      <Flags>
        <MainUnitHasCreateFormStatements Value="False"/>
        <MainUnitHasTitleStatement Value="False"/>
        <MainUnitHasScaledStatement Value="False"/>
        <CompatibilityMode Value="True"/>
      </Flags>
      <SessionStorage Value="None"/>
      <Title Value="EPANET 2"/>
      <ResourceType Value="res"/>
      <UseXPManifest Value="True"/>
      <XPManifest>
        <DpiAware Value="False"/>
      </XPManifest>
      <Icon Value="0"/>
    </General>
    <VersionInfo>
      <UseVersionInfo Value="True"/>
      <MajorVersionNr Value="2"/>
      <MinorVersionNr Value="2"/>
      <StringTable FileDescription="EPANET 2.2 (Lazarus build)" ProductName="EPANET 2" ProductVersion="2.2"/>
    </VersionInfo>
    <BuildModes Count="1">
      <Item1 Name="default" Default="True"/>
    </BuildModes>
    <PublishOptions>
      <Version Value="2"/>
    </PublishOptions>
    <RunParams>
      <FormatVersion Value="2"/>
    </RunParams>
    <RequiredPackages Count="3">
      <Item1>
        <PackageName Value="Printer4Lazarus"/>
      </Item1>
      <Item2>
        <PackageName Value="TAChartLazarusPkg"/>
      </Item2>
      <Item3>
        <PackageName Value="LCL"/>
      </Item3>
    </RequiredPackages>
    <Units Count="%(count)d">
%(units)s
    </Units>
  </ProjectOptions>
  <CompilerOptions>
    <Version Value="11"/>
    <Target>
      <Filename Value="../../bin/Epanet2w_DH"/>
    </Target>
    <SearchPaths>
      <IncludeFiles Value="$(ProjOutDir)"/>
      <OtherUnitFiles Value="../components"/>
      <UnitOutputDirectory Value="../../lib/$(TargetCPU)-$(TargetOS)"/>
    </SearchPaths>
    <Parsing>
      <SyntaxOptions>
        <SyntaxMode Value="Delphi"/>
      </SyntaxOptions>
    </Parsing>
    <CodeGeneration>
      <TargetCPU Value="i386"/>
      <TargetOS Value="win32"/>
    </CodeGeneration>
    <Linking>
      <Debugging>
        <GenerateDebugInfo Value="False"/>
      </Debugging>
      <Options>
        <Win32>
          <GraphicApplication Value="True"/>
        </Win32>
      </Options>
    </Linking>
  </CompilerOptions>
</CONFIG>
'''


def main():
    src = open(os.path.join(APP, 'Epanet2w.lpr'), encoding='latin-1').read()
    units = re.findall(r"^\s+(\w+) in '(\w+\.pas)'(?: \{(\w+)\})?", src, re.M)
    items = ['      <Unit0>\n        <Filename Value="Epanet2w.lpr"/>\n'
             '        <IsPartOfProject Value="True"/>\n      </Unit0>']
    k = 1
    allu = list(units) + [(a, '../components/' + b, c) for a, b, c in COMPS]
    for name, fn, form in allu:
        s = ('      <Unit%d>\n        <Filename Value="%s"/>\n'
             '        <IsPartOfProject Value="True"/>\n') % (k, fn)
        if form:
            s += ('        <ComponentName Value="%s"/>\n'
                  '        <HasResources Value="True"/>\n'
                  '        <ResourceBaseClass Value="Form"/>\n') % form
        s += '        <UnitName Value="%s"/>\n      </Unit%d>' % (name, k)
        items.append(s)
        k += 1
    out = TEMPLATE % {'count': k, 'units': '\n'.join(items)}
    with open(os.path.join(APP, 'Epanet2w.lpi'), 'w', encoding='utf-8',
              newline='\n') as f:
        f.write(out)
    print('units:', k)


if __name__ == '__main__':
    main()
