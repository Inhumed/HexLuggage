; A small Inno Setup installer for the tests. Build it with ISCC.exe /DNumber=1, and /DHang for one that never ends.
#ifndef Number
  #define Number "1"
#endif

[Setup]
AppId=PackagingSample{#Number}
AppName=Packaging Sample {#Number}
AppVersion={#Number}.0
AppVerName=Packaging Sample {#Number}
AppPublisher=Packaging Tests
DefaultDirName={autopf}\Packaging Sample {#Number}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#ifdef Hang
OutputBaseFilename=sample-hang
#else
OutputBaseFilename=sample-{#Number}
#endif

[Files]
Source: "{win}\System32\where.exe"; DestDir: "{app}"; DestName: "sample.exe"; Flags: external

[Registry]
Root: HKLM; Subkey: "SOFTWARE\PackagingSample{#Number}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "SOFTWARE\PackagingSample{#Number}"; ValueType: string; ValueName: "Path"; ValueData: "{app}"
Root: HKLM; Subkey: "SOFTWARE\PackagingSample{#Number}"; ValueType: string; ValueName: "Extra"; ValueData: "{param:EXTRA|none}"

#ifdef Hang
[Code]
function InitializeSetup: Boolean;
begin
  Sleep(1800000);
  Result := True;
end;
#endif
