; ================================================
; Common.iss - Simple Excel Viewer 公共安装与卸载配置 (Inno Setup 7+)
; ================================================
#if Ver < EncodeVer(7,0,0)
  #error Inno Setup 7.0 or newer is required to compile this installer.
#endif

#define MyAppName "Simple Excel Viewer"
#define MyAppName2 "SimpleExcelViewer"
#define MyAppPublisher "RainbowWolfer"
#define MyAppCompanyName "RainbowWolfer"
#define MyAppURL "https://github.com/RainbowWolfer/SimpleExcelViewer"
#define MyAppExeName "SimpleExcelViewer.exe"
#define MyAppAssocName "CSV File"
#define MyAppAssocExt ".csv"
#define MyAppAssocKey StringChange(MyAppAssocName, " ", "") + MyAppAssocExt
#define MyAppDataDir "{localappdata}\" + MyAppCompanyName + "\" + MyAppName2

#ifndef TargetArch
  #define TargetArch "x64"
#endif

#if TargetArch == "arm64"
  #define TargetRid "win-arm64"
  #define ArchTag "ARM64"
  #define ArchAllowed "arm64"
  #define ArchInstall64 "arm64"
#else
  #define TargetRid "win-x64"
  #define ArchTag "Win64"
  #define ArchAllowed "x64compatible"
  #define ArchInstall64 "x64compatible"
#endif

#ifndef BuildOutputDir
  #define BuildOutputDir "..\bin\Publish\" + TargetRid
#endif

#define MainExePath BuildOutputDir + "\" + MyAppExeName
#define CopyrightYear GetDateTimeString('yyyy', '', '')
#if FileExists(MainExePath)
  #define ExeFileVersion GetVersionNumbersString(MainExePath)
#else
  #define ExeFileVersion "0.1.0.0"
#endif

#ifndef MyAppVersion
  #if Copy(ExeFileVersion, Len(ExeFileVersion) - 1, 2) == ".0"
    #define MyAppVersion Copy(ExeFileVersion, 1, Len(ExeFileVersion) - 2)
  #else
    #define MyAppVersion ExeFileVersion
  #endif
#endif

#ifndef SetupOutputDir
  #define SetupOutputDir ".\Output"
#endif

#ifndef SetupOutputBaseFilename
  #define SetupOutputBaseFilename MyAppName2 + "_V" + MyAppVersion + "_" + ArchTag + "_Installer"
#endif

[Setup]
AppId={{0FFB139D-E4D4-4AE9-BAA3-51F982817A5F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}

VersionInfoVersion={#ExeFileVersion}
VersionInfoTextVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#ExeFileVersion}
VersionInfoProductTextVersion={#MyAppVersion}
VersionInfoCompany={#MyAppCompanyName}
VersionInfoDescription={#MyAppName} Installer
VersionInfoCopyright=Copyright (C) {#CopyrightYear} {#MyAppPublisher}

DefaultDirName={autopf}\{#MyAppCompanyName}\{#MyAppName}
SetupIconFile=..\SimpleExcelViewer\Icon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

WizardStyle=modern dynamic
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ShowLanguageDialog=auto

Compression=lzma2/ultra
SolidCompression=yes
OutputDir={#SetupOutputDir}
OutputBaseFilename={#SetupOutputBaseFilename}

LicenseFile=..\LICENSE
ArchitecturesAllowed={#ArchAllowed}
ArchitecturesInstallIn64BitMode={#ArchInstall64}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[CustomMessages]
english.ContextMenuName=Open With SimpleExcelViewer
chinesesimplified.ContextMenuName=使用 SimpleExcelViewer 打开
french.ContextMenuName=Ouvrir avec SimpleExcelViewer
german.ContextMenuName=Mit SimpleExcelViewer öffnen
italian.ContextMenuName=Apri con SimpleExcelViewer
japanese.ContextMenuName=SimpleExcelViewer で開く
korean.ContextMenuName=SimpleExcelViewer로 열기
russian.ContextMenuName=Открыть с помощью SimpleExcelViewer
spanish.ContextMenuName=Abrir con SimpleExcelViewer

english.CreateUninstallShortcut=Create uninstall shortcut in Start Menu
chinesesimplified.CreateUninstallShortcut=在开始菜单中创建卸载快捷方式
french.CreateUninstallShortcut=Créer un raccourci de désinstallation dans le menu Démarrer
german.CreateUninstallShortcut=Deinstallationsverknüpfung im Startmenü erstellen
italian.CreateUninstallShortcut=Crea collegamento di disinstallazione nel menu Start
japanese.CreateUninstallShortcut=スタートメニューにアンインストールショートカットを作成
korean.CreateUninstallShortcut=시작 메뉴에 제거 바로가기 만들기
russian.CreateUninstallShortcut=Создать ярлык удаления в меню Пуск
spanish.CreateUninstallShortcut=Crear acceso directo de desinstalación en el menú Inicio

english.UninstallProgram=Uninstall {#MyAppName}
chinesesimplified.UninstallProgram=卸载 {#MyAppName}
french.UninstallProgram=Désinstaller {#MyAppName}
german.UninstallProgram={#MyAppName} deinstallieren
italian.UninstallProgram=Disinstalla {#MyAppName}
japanese.UninstallProgram={#MyAppName} をアンインストール
korean.UninstallProgram={#MyAppName} 제거
russian.UninstallProgram=Удалить {#MyAppName}
spanish.UninstallProgram=Desinstalar {#MyAppName}

english.UninstallWizardTitle=Uninstall Wizard - Simple Excel Viewer
chinesesimplified.UninstallWizardTitle=卸载向导 - Simple Excel Viewer
french.UninstallWizardTitle=Assistant de désinstallation - Simple Excel Viewer
german.UninstallWizardTitle=Deinstallations-Assistent - Simple Excel Viewer
italian.UninstallWizardTitle=Procedura guidata di disinstallazione - Simple Excel Viewer
japanese.UninstallWizardTitle=アンインストールウィザード - Simple Excel Viewer
korean.UninstallWizardTitle=제거 마법사 - Simple Excel Viewer
russian.UninstallWizardTitle=Мастер удаления - Simple Excel Viewer
spanish.UninstallWizardTitle=Asistente de desinstalación - Simple Excel Viewer

english.UninstallProcessRunning=Warning: SimpleExcelViewer is detected to be running.%nClicking "Continue Uninstall" will force close the program.
chinesesimplified.UninstallProcessRunning=警告：检测到 SimpleExcelViewer 正在运行。%n点击“继续卸载”将会强制关闭该程序。
french.UninstallProcessRunning=Avertissement : SimpleExcelViewer est détecté en cours d'exécution.%nCliquer sur "Continuer la désinstallation" fermera de force le programme.
german.UninstallProcessRunning=Warnung: SimpleExcelViewer wird als laufend erkannt.%nDurch Klicken auf "Weiter deinstallieren" wird das Programm zwangsweise geschlossen.
italian.UninstallProcessRunning=Avviso: SimpleExcelViewer è in esecuzione.%nCliccando su "Continua disinstallazione" il programma verrà chiuso forzatamente.
japanese.UninstallProcessRunning=警告：SimpleExcelViewer が実行中であることが検出されました。%n「続行してアンインストール」をクリックするとプログラムが強制終了されます。
korean.UninstallProcessRunning=경고: SimpleExcelViewer가 실행 중인 것으로 감지되었습니다.%n"계속 제거"를 클릭하면 프로그램이 강제 종료됩니다.
russian.UninstallProcessRunning=Предупреждение: Обнаружено, что SimpleExcelViewer запущен.%nНажатие "Продолжить удаление" принудительно закроет программу.
spanish.UninstallProcessRunning=Advertencia: SimpleExcelViewer se está ejecutando.%nHacer clic en "Continuar desinstalación" cerrará forzosamente el programa.

english.UninstallPreparing=You are about to uninstall SimpleExcelViewer.
chinesesimplified.UninstallPreparing=您正在准备卸载 SimpleExcelViewer。
french.UninstallPreparing=Vous êtes sur le point de désinstaller SimpleExcelViewer.
german.UninstallPreparing=Sie sind dabei, SimpleExcelViewer zu deinstallieren.
italian.UninstallPreparing=Stai per disinstallare SimpleExcelViewer.
japanese.UninstallPreparing=SimpleExcelViewer をアンインストールしようとしています。
korean.UninstallPreparing=SimpleExcelViewer를 제거하려고 합니다.
russian.UninstallPreparing=Вы собираетесь удалить SimpleExcelViewer.
spanish.UninstallPreparing=Está a punto de desinstalar SimpleExcelViewer.

english.KeepUserData=Keep user configuration data (located in AppData/Local directory)
chinesesimplified.KeepUserData=保留用户配置数据 (位于 AppData/Local 目录中)
french.KeepUserData=Conserver les données de configuration utilisateur (situées dans le répertoire AppData/Local)
german.KeepUserData=Benutzerkonfigurationsdaten beibehalten (im AppData/Local-Verzeichnis)
italian.KeepUserData=Mantieni i dati di configurazione utente (situati nella directory AppData/Local)
japanese.KeepUserData=ユーザー設定データを保持する (AppData/Local ディレクトリにあります)
korean.KeepUserData=사용자 구성 데이터 유지 (AppData/Local 디렉토리에 위치)
russian.KeepUserData=Сохранить данные конфигурации пользователя (расположены в каталоге AppData/Local)
spanish.KeepUserData=Conservar los datos de configuración del usuario (en AppData/Local)

english.ContinueUninstall=Continue Uninstall
chinesesimplified.ContinueUninstall=继续卸载
french.ContinueUninstall=Continuer la désinstallation
german.ContinueUninstall=Weiter deinstallieren
italian.ContinueUninstall=Continua disinstallazione
japanese.ContinueUninstall=アンインストールを続行
korean.ContinueUninstall=계속 제거
russian.ContinueUninstall=Продолжить удаление
spanish.ContinueUninstall=Continuar desinstalación

english.UninstallCancel=Cancel
chinesesimplified.UninstallCancel=取消
french.UninstallCancel=Annuler
german.UninstallCancel=Abbrechen
italian.UninstallCancel=Annulla
japanese.UninstallCancel=キャンセル
korean.UninstallCancel=취소
russian.UninstallCancel=Отмена
spanish.UninstallCancel=Cancelar

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "uninstshortcut"; Description: "{cm:CreateUninstallShortcut}"; GroupDescription: "{cm:AdditionalIcons}"

[Registry]
Root: HKA; Subkey: "Software\Classes\{#MyAppAssocKey}"; ValueType: string; ValueName: ""; ValueData: "{#MyAppAssocName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#MyAppAssocKey}"; ValueType: string; ValueName: "FriendlyTypeName"; ValueData: "{#MyAppAssocName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#MyAppAssocKey}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#MyAppAssocKey}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#MyAppAssocExt}\OpenWithProgids"; ValueType: string; ValueName: "{#MyAppAssocKey}"; ValueData: ""; Flags: uninsdeletevalue

; 资源管理器右键快捷打开支持 (.csv / .tsv / .xlsx / .xls / .xlsb / .jsonl / .ndjson)
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.csv\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: ""; ValueData: "{cm:ContextMenuName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.csv\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.csv\shell\OpenWithSimpleExcelViewer\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tsv\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: ""; ValueData: "{cm:ContextMenuName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tsv\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.tsv\shell\OpenWithSimpleExcelViewer\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xlsx\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: ""; ValueData: "{cm:ContextMenuName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xlsx\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xlsx\shell\OpenWithSimpleExcelViewer\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xls\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: ""; ValueData: "{cm:ContextMenuName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xls\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xls\shell\OpenWithSimpleExcelViewer\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xlsb\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: ""; ValueData: "{cm:ContextMenuName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xlsb\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.xlsb\shell\OpenWithSimpleExcelViewer\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jsonl\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: ""; ValueData: "{cm:ContextMenuName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jsonl\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.jsonl\shell\OpenWithSimpleExcelViewer\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ndjson\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: ""; ValueData: "{cm:ContextMenuName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ndjson\shell\OpenWithSimpleExcelViewer"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.ndjson\shell\OpenWithSimpleExcelViewer\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#MyAppExeName}"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

[Icons]
Name: "{autoprograms}\{#MyAppCompanyName}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; WorkingDir: "{app}"
Name: "{autoprograms}\{#MyAppCompanyName}\{#MyAppName}\{cm:UninstallProgram}"; Filename: "{uninstallexe}"; Tasks: uninstshortcut

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
#include "CodeDependencies.iss"

function InitializeSetup: Boolean;
begin
  Dependency_AddDotNet100Desktop;
  Result := True;
end;

var
  ShouldDeleteAppData: Boolean;

function IsAppProcessRunning(): Boolean;
var
  ResultCode, I: Integer;
  Output: TExecOutput;
  Prefix: String;
begin
  Result := False;
  Prefix := '"' + Lowercase('{#MyAppExeName}') + '",';
  if ExecAndCaptureOutput(ExpandConstant('{sys}\tasklist.exe'),
    '/NH /FO CSV /FI "IMAGENAME eq {#MyAppExeName}"', '',
    SW_HIDE, ewWaitUntilTerminated, ResultCode, Output) and (ResultCode = 0) then
  begin
    for I := 0 to GetArrayLength(Output.StdOut) - 1 do
    begin
      if Pos(Prefix, Lowercase(Trim(Output.StdOut[I]))) = 1 then
      begin
        Result := True;
        exit;
      end;
    end;
  end;
end;

procedure ForceStopAppProcess();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExeName} /T', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function PromptUninstallOptions(): Boolean;
var
  CustomForm: TSetupForm;
  ProcessRunning: Boolean;
  InfoLabel: TNewStaticText;
  KeepDataCheck: TNewCheckBox;
  BtnUninstall, BtnCancel: TNewButton;
  BtnWidth, BtnHeight, MarginX: Integer;
begin
  if UninstallSilent then
  begin
    if IsAppProcessRunning() then
    begin
      ForceStopAppProcess();
    end;
    ShouldDeleteAppData := False;
    Result := True;
    exit;
  end;

  Result := False;
  ShouldDeleteAppData := False;
  ProcessRunning := IsAppProcessRunning();

  // CreateCustomForm 内部自动按当前 DPI 缩放窗口尺寸，传参保持 100% DPI 基准值
  CustomForm := CreateCustomForm(480, 210, False, True);
  try
    CustomForm.Caption := ExpandConstant('{cm:UninstallWizardTitle}');
    CustomForm.Position := poScreenCenter;

    MarginX := ScaleX(20);

    InfoLabel := TNewStaticText.Create(CustomForm);
    InfoLabel.Parent := CustomForm;
    InfoLabel.Left := MarginX;
    InfoLabel.Top := ScaleY(18);
    InfoLabel.AutoSize := False;
    InfoLabel.Width := CustomForm.ClientWidth - (MarginX * 2);
    InfoLabel.Height := ScaleY(105);
    InfoLabel.WordWrap := True;
    if ProcessRunning then
      InfoLabel.Caption := ExpandConstant('{cm:UninstallProcessRunning}')
    else
      InfoLabel.Caption := ExpandConstant('{cm:UninstallPreparing}');

    KeepDataCheck := TNewCheckBox.Create(CustomForm);
    KeepDataCheck.Parent := CustomForm;
    KeepDataCheck.Left := MarginX;
    KeepDataCheck.Top := ScaleY(130);
    KeepDataCheck.Width := CustomForm.ClientWidth - (MarginX * 2);
    KeepDataCheck.Height := ScaleY(24);
    KeepDataCheck.Caption := ExpandConstant('{cm:KeepUserData}');
    KeepDataCheck.Checked := True;

    BtnWidth := CustomForm.CalculateButtonWidth([
      ExpandConstant('{cm:ContinueUninstall}'),
      ExpandConstant('{cm:UninstallCancel}')
    ]);
    BtnHeight := ScaleY(26);

    BtnCancel := TNewButton.Create(CustomForm);
    BtnCancel.Parent := CustomForm;
    BtnCancel.Caption := ExpandConstant('{cm:UninstallCancel}');
    BtnCancel.ModalResult := mrCancel;
    BtnCancel.Cancel := True;
    BtnCancel.Width := BtnWidth;
    BtnCancel.Height := BtnHeight;
    BtnCancel.Left := CustomForm.ClientWidth - MarginX - BtnWidth;
    BtnCancel.Top := CustomForm.ClientHeight - ScaleY(16) - BtnHeight;

    BtnUninstall := TNewButton.Create(CustomForm);
    BtnUninstall.Parent := CustomForm;
    BtnUninstall.Caption := ExpandConstant('{cm:ContinueUninstall}');
    BtnUninstall.ModalResult := mrOk;
    BtnUninstall.Default := True;
    BtnUninstall.Width := BtnWidth;
    BtnUninstall.Height := BtnHeight;
    BtnUninstall.Left := BtnCancel.Left - ScaleX(10) - BtnWidth;
    BtnUninstall.Top := BtnCancel.Top;

    if CustomForm.ShowModal() = mrOk then
    begin
      if ProcessRunning then
      begin
        ForceStopAppProcess();
      end;
      ShouldDeleteAppData := not KeepDataCheck.Checked;
      Result := True;
    end;
  finally
    CustomForm.Free;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if not PromptUninstallOptions() then
    begin
      Abort;
    end;
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    if ShouldDeleteAppData then
    begin
      DelTree(ExpandConstant('{#MyAppDataDir}'), True, True, True);
    end;
  end;
end;
