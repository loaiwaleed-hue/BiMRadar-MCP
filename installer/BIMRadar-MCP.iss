; BIMRadar MCP - Setup wizard (Inno Setup 6). Built by CI: see .github/workflows/build.yml.
; Compile:  ISCC.exe /DAppVersion=0.1.0 /DNumericVersion=0.1.0.0 /DStageDir=<stage> /DOutDir=<out> installer\BIMRadar-MCP.iss
; Per user, no admin. Installs under %LOCALAPPDATA%\BIMRadar\Mcp\. The Claude connection is made by the server exe itself:
;   BIMRadar.Mcp.Server.exe --register-claude / --unregister-claude   (C#, unit tested; this script only calls it).

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#ifndef NumericVersion
  #define NumericVersion "0.0.0.0"
#endif
#ifndef StageDir
  #define StageDir "..\stage"
#endif
#ifndef OutDir
  #define OutDir "..\out"
#endif

[Setup]
AppId={{6F0D8B1E-3C52-4E9A-B7A4-2D9E5C81A0F7}
AppName=BIMRadar MCP
AppVersion={#AppVersion}
AppVerName=BIMRadar MCP {#AppVersion}
AppPublisher=BIMRadar
VersionInfoVersion={#NumericVersion}
DefaultDirName={localappdata}\BIMRadar\Mcp
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutDir}
OutputBaseFilename=BIMRadar-MCP-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=BIMRadar MCP
SetupLogging=yes
CloseApplications=no
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "addin2022"; Description: "Revit 2022 add-in"; GroupDescription: "Revit add-in (one for each Revit year found):"
Name: "addin2023"; Description: "Revit 2023 add-in"; GroupDescription: "Revit add-in (one for each Revit year found):"
Name: "addin2024"; Description: "Revit 2024 add-in"; GroupDescription: "Revit add-in (one for each Revit year found):"
Name: "addin2025"; Description: "Revit 2025 add-in"; GroupDescription: "Revit add-in (one for each Revit year found):"
Name: "addin2026"; Description: "Revit 2026 add-in"; GroupDescription: "Revit add-in (one for each Revit year found):"
Name: "addin2027"; Description: "Revit 2027 add-in"; GroupDescription: "Revit add-in (one for each Revit year found):"
Name: "pyrevit"; Description: "pyRevit extension"; GroupDescription: "pyRevit:"; Flags: unchecked; Check: PyRevitFound
Name: "claude"; Description: "Connect BIMRadar to Claude (needs the Claude desktop app)"; GroupDescription: "Claude:"

[Files]
; Server: the destination is the plain server folder, or a versioned one when the exe is in use (see ServerDir).
Source: "{#StageDir}\server\BIMRadar.Mcp.Server.exe"; DestDir: "{code:ServerDir}"; Flags: ignoreversion
Source: "{#StageDir}\claude-desktop.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
; Revit add-in: manifest + DLL of the matching year (same paths as a manual install)
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2022"; Flags: ignoreversion; Tasks: addin2022
Source: "{#StageDir}\addin\R22\BIMRadar.Mcp.Revit.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2022\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2022
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2023"; Flags: ignoreversion; Tasks: addin2023
Source: "{#StageDir}\addin\R23\BIMRadar.Mcp.Revit.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2023\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2023
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024"; Flags: ignoreversion; Tasks: addin2024
Source: "{#StageDir}\addin\R24\BIMRadar.Mcp.Revit.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2024
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2025"; Flags: ignoreversion; Tasks: addin2025
Source: "{#StageDir}\addin\R25\BIMRadar.Mcp.Revit.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2025\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2025
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026"; Flags: ignoreversion; Tasks: addin2026
Source: "{#StageDir}\addin\R26\BIMRadar.Mcp.Revit.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2026
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2027"; Flags: ignoreversion; Tasks: addin2027
Source: "{#StageDir}\addin\R27\BIMRadar.Mcp.Revit.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2027\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2027
; pyRevit extension (carries the DLLs of every year in bin\R<yy>)
Source: "{#StageDir}\pyrevit\BIMRadar-MCP.extension\*"; DestDir: "{userappdata}\pyRevit\Extensions\BIMRadar-MCP.extension"; Flags: ignoreversion recursesubdirs createallsubdirs; Tasks: pyrevit

[Registry]
; Where the server really is (plain or versioned folder): the uninstaller reads it.
Root: HKCU; Subkey: "Software\BIMRadar\Mcp"; ValueType: string; ValueName: "ServerExe"; ValueData: "{code:ServerExe}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\BIMRadar\Mcp"; ValueType: dword; ValueName: "PyRevit"; ValueData: 1; Flags: uninsdeletekey; Tasks: pyrevit

[UninstallDelete]
Type: filesandordirs; Name: "{app}\server"
Type: filesandordirs; Name: "{app}\tools"

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\claude-desktop.ps1"" -Action Restart"; Description: "Close and reopen Claude Desktop now"; Flags: postinstall runhidden skipifsilent unchecked; Check: OfferClaudeRestart

[Code]
const
  ServerExeName = 'BIMRadar.Mcp.Server.exe';

var
  TasksPrepared: Boolean;
  ServerDirCache: String;
  ClaudeConnected: Boolean;
  ClaudeFailed: Boolean;
  ClaudeRunning: Boolean;

// ------------------------------------------------------------------ detection

function RevitFound(Year: Integer): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
  Ys: String;
begin
  Ys := IntToStr(Year);
  Result := FileExists(ExpandConstant('{commonpf64}\Autodesk\Revit ') + Ys + '\Revit.exe') or
            FileExists(ExpandConstant('{commonpf32}\Autodesk\Revit ') + Ys + '\Revit.exe');
  if (not Result) and RegGetSubkeyNames(HKLM64, 'SOFTWARE\Autodesk\Revit', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if (Names[I] = Ys) or (Pos('Revit ' + Ys, Names[I]) > 0) then
        Result := True;
end;

function PyRevitFound: Boolean;
begin
  Result := DirExists(ExpandConstant('{userappdata}\pyRevit-Master')) or
            DirExists(ExpandConstant('{userappdata}\pyRevit')) or
            FileExists(ExpandConstant('{commonpf64}\pyRevit CLI\pyrevit.exe')) or
            FileExists(ExpandConstant('{commonpf32}\pyRevit CLI\pyrevit.exe')) or
            (FileSearch('pyrevit.exe', GetEnv('PATH')) <> '');
end;

function ClaudeDesktopFound: Boolean;
var
  Rec: TFindRec;
begin
  Result := DirExists(ExpandConstant('{userappdata}\Claude')) or
            DirExists(ExpandConstant('{localappdata}\AnthropicClaude'));
  if not Result then
    if FindFirst(ExpandConstant('{localappdata}\Packages\Claude_*'), Rec) then
    begin
      Result := True;
      FindClose(Rec);
    end;
end;

function ProcessRunning(const ImageName: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{cmd}'), '/c tasklist /FI "IMAGENAME eq ' + ImageName + '" /NH | find /I "' + ImageName + '" >nul',
                 '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function ClaudeDesktopRunning: Boolean;
var
  Code: Integer;
begin
  Result := FileExists(ExpandConstant('{app}\tools\claude-desktop.ps1')) and
            Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\tools\claude-desktop.ps1') + '" -Action Running',
                 '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

// ------------------------------------------------------------------ server folder (locked exe -> versioned folder)

function ServerBase: String;
begin
  Result := ExpandConstant('{app}\server');
end;

// Decided once, right before files are copied. When the plain exe cannot be deleted it is in use
// (Claude Desktop is running it), so the new server goes into server\v<version> and the config points there.
procedure ChooseServerDir;
var
  N: Integer;
  Candidate: String;
begin
  ServerDirCache := ServerBase;
  if FileExists(ServerBase + '\' + ServerExeName) and (not DeleteFile(ServerBase + '\' + ServerExeName)) then
  begin
    Candidate := ServerBase + '\v{#AppVersion}';
    N := 2;
    while FileExists(Candidate + '\' + ServerExeName) and (not DeleteFile(Candidate + '\' + ServerExeName)) do
    begin
      Candidate := ServerBase + '\v{#AppVersion}-' + IntToStr(N);
      N := N + 1;
    end;
    ServerDirCache := Candidate;
  end;
end;

function ServerDir(Param: String): String;
begin
  if ServerDirCache = '' then
    Result := ServerBase
  else
    Result := ServerDirCache;
end;

function ServerExe(Param: String): String;
begin
  Result := ServerDir('') + '\' + ServerExeName;
end;

procedure RemoveOldServerFolders;
var
  Rec: TFindRec;
  Dir: String;
begin
  if FindFirst(ServerBase + '\v*', Rec) then
  begin
    try
      repeat
        if (Rec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Dir := ServerBase + '\' + Rec.Name;
          if CompareText(Dir, ServerDir('')) <> 0 then
            DelTree(Dir, True, True, True);
        end;
      until not FindNext(Rec);
    finally
      FindClose(Rec);
    end;
  end;
end;

// ------------------------------------------------------------------ wizard

function TaskIndex(const Caption: String): Integer;
var
  I: Integer;
begin
  Result := -1;
  for I := 0 to WizardForm.TasksList.Items.Count - 1 do
    if WizardForm.TasksList.ItemCaption[I] = Caption then
    begin
      Result := I;
      Exit;
    end;
end;

procedure GreyOut(const Caption, Note: String);
var
  Idx: Integer;
begin
  Idx := TaskIndex(Caption);
  if Idx < 0 then Exit;
  WizardForm.TasksList.Checked[Idx] := False;
  WizardForm.TasksList.ItemEnabled[Idx] := False;
  WizardForm.TasksList.ItemCaption[Idx] := Caption + Note;
end;

procedure PrepareTasksPage;
var
  Y: Integer;
begin
  for Y := 2022 to 2027 do
    if not RevitFound(Y) then
      GreyOut('Revit ' + IntToStr(Y) + ' add-in', '  (Revit ' + IntToStr(Y) + ' not found)');
  if not ClaudeDesktopFound then
    GreyOut('Connect BIMRadar to Claude (needs the Claude desktop app)', '  - Claude Desktop not found');
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Note: String;
  OldH: Integer;
begin
  if (CurPageID = wpSelectTasks) and (not TasksPrepared) then
  begin
    TasksPrepared := True;
    PrepareTasksPage;
  end;

  if CurPageID = wpFinished then
  begin
    Note := '';
    if WizardIsTaskSelected('claude') then
    begin
      if ClaudeConnected then
        Note := Note + #13#10#13#10 + 'Restart Claude Desktop to finish connecting: quit it fully (also from the tray icon), then start it again.'
      else if ClaudeFailed then
        Note := Note + #13#10#13#10 + 'BIMRadar could not be connected to Claude automatically. Your Claude settings were not changed. See the README for the manual step.';
    end;
    if ProcessRunning('Revit.exe') then
      Note := Note + #13#10#13#10 + 'Revit is running: restart Revit to load the add-in.';
    if Note <> '' then
    begin
      WizardForm.FinishedLabel.AutoSize := True;
      OldH := WizardForm.FinishedLabel.Height;
      WizardForm.FinishedLabel.Caption := WizardForm.FinishedLabel.Caption + Note;
      WizardForm.RunList.Top := WizardForm.RunList.Top + (WizardForm.FinishedLabel.Height - OldH);
    end;
  end;
end;

function OfferClaudeRestart: Boolean;
begin
  Result := ClaudeConnected and ClaudeRunning;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Y: Integer;
  Dll: String;
begin
  Result := '';
  // Revit keeps the add-in DLL loaded; replacing it while Revit runs fails. A first install is fine.
  if ProcessRunning('Revit.exe') then
    for Y := 2022 to 2027 do
    begin
      Dll := ExpandConstant('{userappdata}\Autodesk\Revit\Addins\') + IntToStr(Y) + '\BIMRadar.Mcp\BIMRadar.Mcp.Revit.dll';
      if WizardIsTaskSelected('addin' + IntToStr(Y)) and FileExists(Dll) then
      begin
        Result := 'Revit is running and has the BIMRadar add-in loaded. Close Revit, then click Next again.';
        Exit;
      end;
    end;
  Log('Selected tasks: [' + WizardSelectedTasks(False) + '] list items: ' + IntToStr(WizardForm.TasksList.Items.Count));
  for Y := 0 to WizardForm.TasksList.Items.Count - 1 do
    Log('  item ' + IntToStr(Y) + ' [' + WizardForm.TasksList.ItemCaption[Y] + '] checked=' + IntToStr(Ord(WizardForm.TasksList.Checked[Y])) + ' enabled=' + IntToStr(Ord(WizardForm.TasksList.ItemEnabled[Y])));
  ChooseServerDir;
end;

procedure ConnectClaude;
var
  Code: Integer;
begin
  ClaudeConnected := False;
  ClaudeFailed := False;
  if Exec(ServerExe(''), '--register-claude --exe "' + ServerExe('') + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
    ClaudeConnected := True
  else
  begin
    ClaudeFailed := True;
    Log('--register-claude failed, exit code ' + IntToStr(Code));
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if WizardIsTaskSelected('claude') then
    begin
      ConnectClaude;
      if ClaudeConnected then ClaudeRunning := ClaudeDesktopRunning;
    end;
    RemoveOldServerFolders;
  end;
end;

// ------------------------------------------------------------------ uninstall

function HasParam(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Exe: String;
  Code: Integer;
  Remove: Boolean;
begin
  if CurUninstallStep = usUninstall then
  begin
    // 1. take only the bimradar entry out of the Claude config (the server exe does it, with a backup)
    if not RegQueryStringValue(HKCU, 'Software\BIMRadar\Mcp', 'ServerExe', Exe) then
      Exe := ExpandConstant('{app}\server\') + ServerExeName;
    if FileExists(Exe) then
      Exec(Exe, '--unregister-claude', '', SW_HIDE, ewWaitUntilTerminated, Code)
    else
      Log('Server exe not found, Claude config not touched: ' + Exe);
    // 2. the pyRevit extension folder also holds files pyRevit created (cache), so remove it as a whole
    if RegValueExists(HKCU, 'Software\BIMRadar\Mcp', 'PyRevit') then
      DelTree(ExpandConstant('{userappdata}\pyRevit\Extensions\BIMRadar-MCP.extension'), True, True, True);
  end;

  if CurUninstallStep = usPostUninstall then
  begin
    // 3. settings and routines stay unless the user says otherwise
    if UninstallSilent then
      Remove := HasParam('/REMOVEDATA')
    else
      Remove := MsgBox('Also delete your BIMRadar settings, saved routines, logs and audit files?'#13#10#13#10 +
                       'Choose No to keep them (for example before installing a newer version).',
                       mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
    if Remove then
    begin
      DelTree(ExpandConstant('{userappdata}\BIMRadar\Mcp'), True, True, True);
      DelTree(ExpandConstant('{app}'), True, True, True);
    end;
  end;
end;
