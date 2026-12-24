@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "ROOT=%~dp0"
set "OUT=%ROOT%artifacts"
if not exist "%CSC%" (echo ERROR: .NET Framework compiler not found.& exit /b 1)
if not exist "%OUT%" mkdir "%OUT%"

"%CSC%" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32icon:"%ROOT%assets\app.ico" ^
  /resource:"%ROOT%catalogs\models.json",LocalModelStudio.catalogs.models.json ^
  /resource:"%ROOT%assets\webui-zh\index.html",LocalModelStudio.assets.webui_zh.index.html ^
  /resource:"%ROOT%templates\peg-claude-compatible.jinja",LocalModelStudio.templates.peg_claude_compatible.jinja ^
  /out:"%OUT%\LocalModelStudio.exe" ^
  /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll /reference:System.Management.dll ^
  /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll /reference:System.Xml.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll ^
  "%ROOT%src\Domain\EnvironmentSnapshot.cs" ^
  "%ROOT%src\Domain\RepairPlan.cs" "%ROOT%src\Domain\ModelCatalog.cs" ^
  "%ROOT%src\Domain\Deployment.cs" ^
  "%ROOT%src\Hardware\WindowsEnvironmentProbe.cs" "%ROOT%src\Hardware\HostPathScanner.cs" ^
  "%ROOT%src\Feasibility\FeasibilityEvaluator.cs" ^
  "%ROOT%src\Feasibility\HardwarePlanner.cs" "%ROOT%src\Feasibility\PlanProbeCache.cs" ^
  "%ROOT%src\Repair\EnvironmentRepairPlanner.cs" ^
  "%ROOT%src\Repair\EnvironmentRepairExecutor.cs" ^
  "%ROOT%src\Catalog\ModelCatalogService.cs" ^
  "%ROOT%src\Catalog\HuggingFaceDiscoveryService.cs" ^
  "%ROOT%src\Downloads\HashVerifier.cs" "%ROOT%src\Downloads\ResumableDownloader.cs" "%ROOT%src\Downloads\OfficialRuntimeInstaller.cs" "%ROOT%src\Downloads\OfficialToolInstaller.cs" "%ROOT%src\Downloads\NvidiaDriverService.cs" ^
  "%ROOT%src\Deployment\DeploymentPaths.cs" "%ROOT%src\Deployment\ModelStorageSettings.cs" "%ROOT%src\Deployment\RuntimeImporter.cs" "%ROOT%src\Deployment\DeploymentBuilder.cs" "%ROOT%src\Deployment\ModelUninstaller.cs" ^
  "%ROOT%src\Runtime\SharedLogReader.cs" "%ROOT%src\Runtime\AsciiPathHelper.cs" "%ROOT%src\Runtime\ManagedLlamaService.cs" "%ROOT%src\Runtime\FirewallManager.cs" ^
  "%ROOT%src\Domain\Benchmark.cs" "%ROOT%src\Benchmarking\BenchmarkRunner.cs" "%ROOT%src\Benchmarking\BenchmarkReportWriter.cs" "%ROOT%src\Benchmarking\TuningRunner.cs" ^
  "%ROOT%src\Diagnostics\DiagnosticBundle.cs" ^
  "%ROOT%src\Validation\HardwareMatrixValidator.cs" ^
  "%ROOT%src\Automation\AutoDeploymentResolver.cs" ^
  "%ROOT%src\Updates\AppUpdateService.cs" ^
  "%ROOT%src\App\AppInfo.cs" "%ROOT%src\App\AssemblyInfo.cs" "%ROOT%src\App\ManualParameterDialog.cs" "%ROOT%src\App\Program.cs" "%ROOT%src\App\MainForm.cs"

if errorlevel 1 exit /b 1
echo Built: %OUT%\LocalModelStudio.exe
endlocal

