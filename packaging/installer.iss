#define AppName "ShortDrama Downloader"
#define AppVersion "1.0.3"

[Setup]
AppId={{77D651F6-2365-49CE-A10B-B13CB9F87620}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\ShortDramaCN
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\artifacts
OutputBaseFilename=ShortDramaCN-Setup-{#AppVersion}-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\Assets\AppIcon.ico
UninstallDisplayIcon={app}\ShortDramaCN.exe
CloseApplications=yes
SetupLogging=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
chinesesimplified.CreateDesktopIcon=创建桌面快捷方式
english.CreateDesktopIcon=Create a desktop shortcut
chinesesimplified.LaunchApp=启动短剧下载器
english.LaunchApp=Launch ShortDrama Downloader
chinesesimplified.WebView2StartFailed=无法启动 WebView2 安装程序，请检查网络后重试。
english.WebView2StartFailed=Failed to start the WebView2 installer. Please check your internet connection and try again.
chinesesimplified.WebView2InstallFailed=WebView2 安装未完成。请联网安装 Microsoft Edge WebView2 Runtime 后重试。退出码：
english.WebView2InstallFailed=WebView2 installation did not complete. Please install Microsoft Edge WebView2 Runtime and try again. Exit code: 

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\artifacts\downloads\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\ShortDramaCN.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\ShortDramaCN.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ShortDramaCN.exe"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[Code]
function HasWebView2: Boolean;
var Version: String;
begin
  Result := (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'))
    or (RegQueryStringValue(HKLM32, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) and (Version <> '') and (Version <> '0.0.0.0'));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var ExitCode: Integer;
begin
  Result := '';
  if not HasWebView2 then begin
    ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
    if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      Result := CustomMessage('WebView2StartFailed')
    else if not HasWebView2 then
      Result := CustomMessage('WebView2InstallFailed') + IntToStr(ExitCode);
  end;
end;
