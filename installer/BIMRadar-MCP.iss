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
; Every run starts from the defaults (all tasks ticked where they apply), so running Setup again repairs everything and a task that was
; unticked or greyed out once is never remembered as "off".
UsePreviousTasks=no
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
Name: "nw2022"; Description: "Navisworks 2022 plugin"; GroupDescription: "Navisworks plugin (one for each Navisworks year found):"
Name: "nw2023"; Description: "Navisworks 2023 plugin"; GroupDescription: "Navisworks plugin (one for each Navisworks year found):"
Name: "nw2024"; Description: "Navisworks 2024 plugin"; GroupDescription: "Navisworks plugin (one for each Navisworks year found):"
Name: "nw2025"; Description: "Navisworks 2025 plugin"; GroupDescription: "Navisworks plugin (one for each Navisworks year found):"
Name: "nw2026"; Description: "Navisworks 2026 plugin"; GroupDescription: "Navisworks plugin (one for each Navisworks year found):"
Name: "nw2027"; Description: "Navisworks 2027 plugin"; GroupDescription: "Navisworks plugin (one for each Navisworks year found):"
Name: "pyrevit"; Description: "pyRevit extension"; GroupDescription: "pyRevit:"; Flags: unchecked; Check: PyRevitFound
Name: "claude"; Description: "Connect BIMRadar to Claude (also when Claude Desktop is not installed yet)"; GroupDescription: "Claude:"

[Files]
; Server: the destination is the plain server folder, or a versioned one when the exe is in use (see ServerDir).
Source: "{#StageDir}\server\BIMRadar.Mcp.Server.exe"; DestDir: "{code:ServerDir}"; Flags: ignoreversion
Source: "{#StageDir}\claude-desktop.ps1"; DestDir: "{app}\tools"; Flags: ignoreversion
; The same helper, extracted to {tmp} before anything is installed: it detects a running Claude Desktop in InitializeSetup.
Source: "{#StageDir}\claude-desktop.ps1"; DestDir: "{tmp}"; Flags: dontcopy
; Navisworks detection (shared with install.ps1), also run before anything is installed.
Source: "{#StageDir}\navisworks-detect.ps1"; Flags: dontcopy
; Revit add-in: manifest + every DLL of the matching year (the add-in, the code engine's compiler and Roslyn: they must sit in the same folder).
; Revit 2027 gets its own manifest (add-in dependency isolation), installed under the usual name.
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2022"; Flags: ignoreversion; Tasks: addin2022
Source: "{#StageDir}\addin\R22\*.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2022\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2022
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2023"; Flags: ignoreversion; Tasks: addin2023
Source: "{#StageDir}\addin\R23\*.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2023\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2023
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024"; Flags: ignoreversion; Tasks: addin2024
Source: "{#StageDir}\addin\R24\*.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2024
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2025"; Flags: ignoreversion; Tasks: addin2025
Source: "{#StageDir}\addin\R25\*.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2025\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2025
Source: "{#StageDir}\addin\BIMRadar.Mcp.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026"; Flags: ignoreversion; Tasks: addin2026
Source: "{#StageDir}\addin\R26\*.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2026
Source: "{#StageDir}\addin\BIMRadar.Mcp.R27.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2027"; DestName: "BIMRadar.Mcp.addin"; Flags: ignoreversion; Tasks: addin2027
Source: "{#StageDir}\addin\R27\*.dll"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2027\BIMRadar.Mcp"; Flags: ignoreversion; Tasks: addin2027
; Navisworks: the whole release bundle as the source. The server exe then builds the per-user bundle from it with only the selected years and binds them to the installed API (InstallNavisworks below).
Source: "{#StageDir}\navisworks\BIMRadar.Mcp.bundle\*"; DestDir: "{app}\navisworks\BIMRadar.Mcp.bundle"; Flags: ignoreversion recursesubdirs createallsubdirs; Tasks: nw2022 nw2023 nw2024 nw2025 nw2026 nw2027
; pyRevit extension (carries the DLLs of every year in bin\R<yy>)
Source: "{#StageDir}\pyrevit\BIMRadar-MCP.extension\*"; DestDir: "{userappdata}\pyRevit\Extensions\BIMRadar-MCP.extension"; Flags: ignoreversion recursesubdirs createallsubdirs; Tasks: pyrevit

[Registry]
; Where the server really is (plain or versioned folder): the uninstaller reads it.
Root: HKCU; Subkey: "Software\BIMRadar\Mcp"; ValueType: string; ValueName: "ServerExe"; ValueData: "{code:ServerExe}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\BIMRadar\Mcp"; ValueType: dword; ValueName: "PyRevit"; ValueData: 1; Flags: uninsdeletekey; Tasks: pyrevit

[UninstallDelete]
Type: filesandordirs; Name: "{app}\server"
Type: filesandordirs; Name: "{app}\tools"
Type: filesandordirs; Name: "{app}\navisworks"

[Run]
; Ticked by default: after Setup, start Claude Desktop so it loads the new connection. Setup never closes Claude itself.
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\claude-desktop.ps1"" -Action Open"; Description: "Open Claude Desktop now"; Flags: postinstall nowait runhidden skipifsilent; Check: OfferOpenClaude

[Code]
const
  ServerExeName = 'BIMRadar.Mcp.Server.exe';

function WinTicks: Cardinal;
external 'GetTickCount@kernel32.dll stdcall';

var
  TasksPrepared: Boolean;
  ServerDirCache: String;
  ClaudeConnected: Boolean;
  ClaudeFailed: Boolean;
  ClaudeReport: String;
  SettingsNote: String;
  ClaudeErrorPage: TOutputMsgWizardPage;
  NavisDir: array[0..5] of String;      // per year (index year - 2022): folder holding Roamer.exe; empty = not found
  NavisProduct: array[0..5] of String;  // 'Manage', 'Simulate' or 'Manage and Simulate'
  NavisFailed: Boolean;

// ------------------------------------------------------------------ install log (%LOCALAPPDATA%\BIMRadar\Mcp\install.log)

function InstallLogPath: String;
begin
  Result := ExpandConstant('{localappdata}\BIMRadar\Mcp\install.log');
end;

procedure InstallLog(const Msg: String);
begin
  ForceDirectories(ExtractFileDir(InstallLogPath));
  SaveStringToFile(InstallLogPath, GetDateTimeString('yyyy-mm-dd hh:nn:ss', '-', ':') + '  ' + Msg + #13#10, True);
  Log(Msg);
end;

procedure LogFileLines(const FileName, Prefix: String);
var
  Lines: TArrayOfString;
  I: Integer;
begin
  if LoadStringsFromFile(FileName, Lines) then
    for I := 0 to GetArrayLength(Lines) - 1 do
      if Trim(Lines[I]) <> '' then InstallLog(Prefix + Lines[I]);
end;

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
            DirExists(ExpandConstant('{localappdata}\AnthropicClaude')) or
            DirExists(ExpandConstant('{localappdata}\Programs\Claude'));
  if not Result then
    if FindFirst(ExpandConstant('{localappdata}\Packages\Claude_*'), Rec) then
    begin
      Result := True;
      FindClose(Rec);
    end;
end;

// The detection rules live in one script, shared with install.ps1 (registry, then uninstall entries, then Program Files).
procedure DetectNavisworks;
var
  Code, I, P, Y: Integer;
  OutFile, Line, Found: String;
  Lines: TArrayOfString;
begin
  Found := '';
  try
    ExtractTemporaryFile('navisworks-detect.ps1');
    OutFile := ExpandConstant('{tmp}\navisworks-found.txt');
    DeleteFile(OutFile);
    if not Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\navisworks-detect.ps1') + '" -OutFile "' + OutFile + '"',
                '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
      InstallLog('Navisworks detection failed, exit code ' + IntToStr(Code));
    if LoadStringsFromFile(OutFile, Lines) then
      for I := 0 to GetArrayLength(Lines) - 1 do
      begin
        Line := Trim(Lines[I]);
        P := Pos('|', Line);
        if P = 0 then Continue;
        Y := StrToIntDef(Copy(Line, P - 4, 4), 0);   // by position before the separator: skips a byte order mark
        if (Y < 2022) or (Y > 2027) then Continue;
        Delete(Line, 1, P);
        P := Pos('|', Line);
        if P = 0 then Continue;
        NavisProduct[Y - 2022] := Copy(Line, 1, P - 1);
        NavisDir[Y - 2022] := Copy(Line, P + 1, Length(Line));
        Found := Found + IntToStr(Y) + ' (' + NavisProduct[Y - 2022] + ': ' + NavisDir[Y - 2022] + ') ';
      end;
  except
    InstallLog('Navisworks detection failed: ' + GetExceptionMessage);
  end;
  InstallLog('Navisworks years found: ' + Found);
end;

function ProcessRunning(const ImageName: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{cmd}'), '/c tasklist /FI "IMAGENAME eq ' + ImageName + '" /NH | find /I "' + ImageName + '" >nul',
                 '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;


// Claude Desktop runs as several "claude" processes (main, GPU, renderer, tray), so the helper script matches them by install folder or
// by the Electron "--type=" switch. The script is extracted to {tmp} for Setup and installed under {app}\tools for the uninstaller.
function ClaudeDesktopRunning(const Script: String): Boolean;
var
  Code: Integer;
begin
  Result := False;
  if (Script <> '') and FileExists(Script) then
    Result := Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -File "' + Script + '" -Action Running',
                   '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function OfferOpenClaude: Boolean;
begin
  Result := ClaudeDesktopFound;
end;

// ------------------------------------------------------------------ "close Revit, Navisworks and Claude Desktop first"

function JoinName(const List, Name: String): String;
begin
  if List = '' then Result := Name else Result := List + ', ' + Name;
end;

function RunningNames(RevitOn, NavisOn, ClaudeOn: Boolean): String;
begin
  Result := '';
  if RevitOn then Result := 'Revit';
  if NavisOn then Result := JoinName(Result, 'Navisworks');
  if ClaudeOn then Result := JoinName(Result, 'Claude Desktop');
end;

function BlockMessage(RevitOn, NavisOn, ClaudeOn: Boolean; const Verb: String): String;
var
  Who: String;
  P: Integer;
begin
  // "A", "A and B" or "A, B and C"
  Who := RunningNames(RevitOn, NavisOn, ClaudeOn);
  P := Length(Who);
  while (P > 0) and (Who[P] <> ',') do P := P - 1;
  if P > 0 then Who := Copy(Who, 1, P - 1) + ' and' + Copy(Who, P + 1, Length(Who));
  Result := 'Please close ' + Who + ' before ' + Verb + '. Running now: ' + RunningNames(RevitOn, NavisOn, ClaudeOn) + '.';
  if RevitOn then
    Result := Result + #13#10#13#10 + 'Save your work and close Revit, then click Retry.';
  if NavisOn then
    Result := Result + #13#10#13#10 + 'Save your work and close Navisworks, then click Retry.';
  if ClaudeOn then
    Result := Result + #13#10#13#10 + 'Claude Desktop is still running in the background. Closing its window is not enough. To close it fully:' + #13#10
      + '  1. Right-click the Claude icon next to the clock (taskbar, bottom right; click ^ if you don''t see it) and choose Quit / Exit.' + #13#10
      + '  ' + #$2014 + ' or ' + #$2014 + #13#10
      + '  2. Press Ctrl+Shift+Esc to open Task Manager, select Claude, and click End task.' + #13#10
      + 'Then click Retry.';
end;

// True when Setup may go on. Silent: never waits, logs and refuses. Interactive: Retry / Cancel until all are closed.
function AppsClosed(const Script, Verb: String; Silent: Boolean): Boolean;
var
  RevitOn, NavisOn, ClaudeOn: Boolean;
  Started: Cardinal;
  Quick: Integer;
begin
  Result := True;
  Quick := 0;
  while True do
  begin
    RevitOn := ProcessRunning('Revit.exe');
    NavisOn := ProcessRunning('Roamer.exe');
    ClaudeOn := ClaudeDesktopRunning(Script);
    if (not RevitOn) and (not NavisOn) and (not ClaudeOn) then Exit;

    InstallLog('Cannot continue: ' + RunningNames(RevitOn, NavisOn, ClaudeOn) + ' running. Close it and run Setup again.');
    if Silent then
    begin
      InstallLog('Silent mode: stopping with exit code 1 (Revit/Navisworks/Claude running).');
      Result := False;
      Exit;
    end;
    Started := WinTicks;
    if MsgBox(BlockMessage(RevitOn, NavisOn, ClaudeOn, Verb), mbError, MB_RETRYCANCEL) <> IDRETRY then
    begin
      Result := False;
      Exit;
    end;
    // message boxes suppressed (/SUPPRESSMSGBOXES without /SILENT): Retry would come back at once, forever
    if WinTicks - Started < 300 then Quick := Quick + 1 else Quick := 0;
    if Quick >= 3 then
    begin
      InstallLog('Message boxes are suppressed: stopping (Revit/Navisworks/Claude running).');
      Result := False;
      Exit;
    end;
  end;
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

// Only Revit and Navisworks years are greyed out. "Connect BIMRadar to Claude" is NEVER greyed out or skipped: the config is written to the standard
// location (and every Store package location found) even when Claude Desktop is not installed yet.
procedure PrepareTasksPage;
var
  Y: Integer;
begin
  for Y := 2022 to 2027 do
    if not RevitFound(Y) then
      GreyOut('Revit ' + IntToStr(Y) + ' add-in', '  (Revit ' + IntToStr(Y) + ' not found)');
  for Y := 2022 to 2027 do
    if NavisDir[Y - 2022] = '' then
      GreyOut('Navisworks ' + IntToStr(Y) + ' plugin', '  (Navisworks ' + IntToStr(Y) + ' not found)')
    else if TaskIndex('Navisworks ' + IntToStr(Y) + ' plugin') >= 0 then
      WizardForm.TasksList.ItemCaption[TaskIndex('Navisworks ' + IntToStr(Y) + ' plugin')] :=
        'Navisworks ' + IntToStr(Y) + ' plugin (' + NavisProduct[Y - 2022] + ')';
end;

procedure InitializeWizard;
begin
  ClaudeErrorPage := CreateOutputMsgPage(wpInfoAfter, 'BIMRadar could not connect to Claude',
    'The files are installed, but the connection to Claude is not working yet.', 'x');
  if FileExists(ExpandConstant('{localappdata}\BIMRadar\Mcp\unins000.exe')) then
    WizardForm.WelcomeLabel2.Caption := 'BIMRadar MCP is already installed on this PC. Running Setup again repairs it: the files, the Revit add-in, the Navisworks plugin, the Claude connection and the settings file (a settings file that already exists is kept as it is).'
      + #13#10#13#10 + WizardForm.WelcomeLabel2.Caption;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (ClaudeErrorPage <> nil) and (PageID = ClaudeErrorPage.ID) and (not ClaudeFailed);
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoTasksInfo + NewLine + NewLine + 'Before you click Install: Revit, Navisworks and Claude Desktop must be closed. Setup checks this and never closes them for you.';
  if WizardIsTaskSelected('claude') then
    Result := Result + NewLine + NewLine + 'BIMRadar will be added to the Claude Desktop configuration, then Setup reads it back to check it. You can open Claude Desktop from the last page.';
  Result := Result + NewLine + NewLine + 'Log of this Setup: ' + InstallLogPath;
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Note: String;
  OldH: Integer;
  Y: Integer;
  AnyAddin: Boolean;
begin
  if (CurPageID = wpSelectTasks) and (not TasksPrepared) then
  begin
    TasksPrepared := True;
    PrepareTasksPage;
  end;

  if (ClaudeErrorPage <> nil) and (CurPageID = ClaudeErrorPage.ID) then
    ClaudeErrorPage.MsgLabel.Caption := ClaudeReport + #13#10#13#10 + 'Log file: ' + InstallLogPath + #13#10#13#10
      + 'What to do: close Claude Desktop completely and run this Setup again. If it still fails, send the log file above to Loay.';

  if CurPageID = wpFinished then
  begin
    Note := '';
    if WizardIsTaskSelected('claude') then
    begin
      if ClaudeConnected then
        Note := Note + #13#10#13#10 + 'BIMRadar is connected to Claude (checked after writing). Open Claude Desktop with the box below.'
      else if ClaudeFailed then
        Note := Note + #13#10#13#10 + 'BIMRadar could NOT be connected to Claude. Log file: ' + InstallLogPath + #13#10 + 'Run this Setup again after closing Claude Desktop completely.';
    end;
    AnyAddin := False;
    for Y := 2022 to 2027 do
      if WizardIsTaskSelected('addin' + IntToStr(Y)) then AnyAddin := True;
    if AnyAddin then
      Note := Note + #13#10#13#10 + 'Revit asks once about an unsigned add-in: choose Always Load.';
    if NavisFailed then
      Note := Note + #13#10#13#10 + 'The Navisworks plugin could NOT be (fully) installed. Close Navisworks and run this Setup again. Log file: ' + InstallLogPath;
    if SettingsNote <> '' then
      Note := Note + #13#10#13#10 + 'Settings: ' + SettingsNote;
    Note := Note + #13#10#13#10 + 'If BIMRadar does not appear in Claude, run this Setup again.';
    WizardForm.FinishedLabel.AutoSize := True;
    OldH := WizardForm.FinishedLabel.Height;
    WizardForm.FinishedLabel.Caption := WizardForm.FinishedLabel.Caption + Note;
    WizardForm.RunList.Top := WizardForm.RunList.Top + (WizardForm.FinishedLabel.Height - OldH);
  end;
end;

function InitializeSetup: Boolean;
var
  Script: String;
  Size: Integer;
  Y: Integer;
  Found: String;
begin
  if FileSize(InstallLogPath, Size) and (Size > 524288) then DeleteFile(InstallLogPath);
  InstallLog('---- BIMRadar MCP Setup {#AppVersion} started' + #13#10 + '     silent=' + IntToStr(Ord(WizardSilent)) + ' cmdline: ' + GetCmdTail);
  Found := '';
  for Y := 2022 to 2027 do
    if RevitFound(Y) then Found := Found + IntToStr(Y) + ' ';
  InstallLog('Revit years found: ' + Found);
  InstallLog('pyRevit found: ' + IntToStr(Ord(PyRevitFound)) + '; Claude Desktop folders found: ' + IntToStr(Ord(ClaudeDesktopFound)));
  Script := '';
  try
    ExtractTemporaryFile('claude-desktop.ps1');
    Script := ExpandConstant('{tmp}\claude-desktop.ps1');
  except
    InstallLog('Could not prepare the Claude Desktop check: ' + GetExceptionMessage);
  end;
  DetectNavisworks;
  Result := AppsClosed(Script, 'installing', WizardSilent);
  if not Result then InstallLog('Setup did not start.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Script: String;
  RevitOn, NavisOn, ClaudeOn: Boolean;
begin
  Result := '';
  // Checked again here: Revit or Claude may have been opened while the wizard was open (also covers re-running a repair).
  Script := ExpandConstant('{tmp}\claude-desktop.ps1');
  RevitOn := ProcessRunning('Revit.exe');
  NavisOn := ProcessRunning('Roamer.exe');
  ClaudeOn := ClaudeDesktopRunning(Script);
  if RevitOn or NavisOn or ClaudeOn then
  begin
    InstallLog('Install blocked: ' + RunningNames(RevitOn, NavisOn, ClaudeOn) + ' running.');
    Result := BlockMessage(RevitOn, NavisOn, ClaudeOn, 'installing') + #13#10#13#10 + '(Then click Next again.)';
    Exit;
  end;
  InstallLog('Selected tasks: [' + WizardSelectedTasks(False) + ']');
  ChooseServerDir;
  InstallLog('Server folder: ' + ServerDir(''));
end;

procedure ConnectClaude;
var
  Code: Integer;
  Report: String;
  Lines: TArrayOfString;
  I: Integer;
  Started: Boolean;
begin
  ClaudeConnected := False;
  ClaudeFailed := False;
  ClaudeReport := '';
  Report := ExpandConstant('{tmp}\claude-register.txt');
  DeleteFile(Report);
  Started := Exec(ServerExe(''), '--register-claude --quiet --exe "' + ServerExe('') + '" --out "' + Report + '"', '', SW_HIDE, ewWaitUntilTerminated, Code);
  InstallLog('--register-claude: started=' + IntToStr(Ord(Started)) + ' exit code ' + IntToStr(Code));
  LogFileLines(Report, '    ');
  if LoadStringsFromFile(Report, Lines) then
    for I := 0 to GetArrayLength(Lines) - 1 do
      if Pos('FAILED', Lines[I]) > 0 then ClaudeReport := ClaudeReport + Lines[I] + #13#10;
  if Started and (Code = 0) then
    ClaudeConnected := True
  else
  begin
    ClaudeFailed := True;
    if ClaudeReport = '' then
      ClaudeReport := 'The BIMRadar server program could not write the Claude configuration (exit code ' + IntToStr(Code) + ').';
  end;
end;

// Second, independent read-back after everything else is done (server folders tidied): the entry is there and points to an existing exe.
procedure VerifyClaude;
var
  Code: Integer;
  Report: String;
  Lines: TArrayOfString;
  I: Integer;
begin
  Report := ExpandConstant('{tmp}\claude-verify.txt');
  DeleteFile(Report);
  if Exec(ServerExe(''), '--verify-claude --quiet --exe "' + ServerExe('') + '" --out "' + Report + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
    InstallLog('--verify-claude: OK, BIMRadar is in the Claude configuration.')
  else
  begin
    InstallLog('--verify-claude: FAILED, exit code ' + IntToStr(Code));
    LogFileLines(Report, '    ');
    ClaudeConnected := False;
    ClaudeFailed := True;
    if LoadStringsFromFile(Report, Lines) then
      for I := 0 to GetArrayLength(Lines) - 1 do
        if Pos('FAILED', Lines[I]) > 0 then ClaudeReport := ClaudeReport + Lines[I] + #13#10;
    if ClaudeReport = '' then ClaudeReport := 'The Claude configuration was written but BIMRadar is not in it when it is read back.';
  end;
end;

// settings.json: created with every switch on when missing (an existing file stays as it is; an unusable one is copied aside and recreated).
procedure EnsureSettings;
var
  Code: Integer;
  Report: String;
  Lines: TArrayOfString;
begin
  Report := ExpandConstant('{tmp}\settings-result.txt');
  DeleteFile(Report);
  if Exec(ServerExe(''), '--ensure-settings --quiet --out "' + Report + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    InstallLog('--ensure-settings: exit code ' + IntToStr(Code))
  else
    InstallLog('--ensure-settings: could not start');
  LogFileLines(Report, '    ');
  SettingsNote := '';
  if LoadStringsFromFile(Report, Lines) and (GetArrayLength(Lines) > 0) then
    SettingsNote := Lines[0];
end;

function NavisBundleDir: String;
begin
  Result := ExpandConstant('{userappdata}\Autodesk\ApplicationPlugins\BIMRadar.Mcp.bundle');
end;

// The bundle with the selected years, each bound to its installed API. Running Setup again rebuilds and rebinds it.
procedure InstallNavisworks;
var
  Y, Code: Integer;
  Years, Report: String;
begin
  NavisFailed := False;
  Years := '';
  for Y := 2022 to 2027 do
    if WizardIsTaskSelected('nw' + IntToStr(Y)) and (NavisDir[Y - 2022] <> '') then
      Years := Years + ' --year "' + IntToStr(Y) + '=' + NavisDir[Y - 2022] + '"';
  if Years = '' then Exit;
  Report := ExpandConstant('{tmp}\navisworks-result.txt');
  DeleteFile(Report);
  if not Exec(ServerExe(''), '--install-navisworks --quiet --source "' + ExpandConstant('{app}\navisworks\BIMRadar.Mcp.bundle') + '" --target "' + NavisBundleDir + '"'
              + Years + ' --out "' + Report + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  NavisFailed := Code <> 0;
  InstallLog('--install-navisworks: exit code ' + IntToStr(Code));
  LogFileLines(Report, '    ');
  if NavisFailed then InstallLog('RESULT: the Navisworks plugin FAILED to install (see the lines above).');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    InstallLog('Files installed. Server: ' + ServerExe(''));
    EnsureSettings;
    InstallNavisworks;
    if WizardIsTaskSelected('claude') then ConnectClaude;
    RemoveOldServerFolders;
    if ClaudeConnected then VerifyClaude;
    if NavisFailed then
      InstallLog('RESULT: INCOMPLETE, the Navisworks plugin is not (fully) installed. Run Setup again.');
    if ClaudeFailed then
      InstallLog('RESULT: installed, but the Claude connection FAILED. ' + ClaudeReport)
    else if ClaudeConnected then
      InstallLog('RESULT: installed and connected to Claude (verified).')
    else
      InstallLog('RESULT: installed (Claude connection was not selected).');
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

// Uninstall follows the same rule as Setup: Revit, Navisworks and Claude Desktop must be closed (Retry / Cancel; silent: stops with a log line).
function InitializeUninstall: Boolean;
begin
  Result := AppsClosed(ExpandConstant('{app}\tools\claude-desktop.ps1'), 'uninstalling', UninstallSilent);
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
    // 2. the Navisworks bundle is written by the server exe, not by [Files], so it is removed here
    DelTree(NavisBundleDir, True, True, True);
    // 3. the pyRevit extension folder also holds files pyRevit created (cache), so remove it as a whole
    if RegValueExists(HKCU, 'Software\BIMRadar\Mcp', 'PyRevit') then
      DelTree(ExpandConstant('{userappdata}\pyRevit\Extensions\BIMRadar-MCP.extension'), True, True, True);
  end;

  if CurUninstallStep = usPostUninstall then
  begin
    // 4. settings and routines stay unless the user says otherwise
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
