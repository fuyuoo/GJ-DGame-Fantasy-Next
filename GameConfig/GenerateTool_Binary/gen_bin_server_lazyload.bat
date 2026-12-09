@echo off
setlocal
pushd "%~dp0"
echo %CD%

if not exist "%~dp0path_define.bat" (
    echo [ERROR] path_define.bat not found in %~dp0
    popd
    endlocal & exit /b 1
)
call "%~dp0path_define.bat"

xcopy /s /e /i /y "%CONF_ROOT%\CustomTemplate\Server\Bin\ConfigSystem.cs" "%WORKSPACE%\GameServer\Server\Entity\Generate\ConfigSystem.cs"

dotnet %LUBAN_DLL% ^
    -t server ^
    -c cs-bin ^
    -d bin ^
    -d json ^
    --conf %CONF_ROOT%\luban.conf ^
    --customTemplateDir %CONF_ROOT%\CustomTemplate\Server\CustomTemplate_Server_LazyLoad ^
    -x tableImporter.name=default ^
    -x code.lineEnding=lf ^
    -x data.lineEnding=lf ^
    -x outputCodeDir=%SERVER_CODE_OUTPATH% ^
    -x bin.outputDataDir=%SERVER_BIN_DATA_OUTPATH% ^
    -x json.outputDataDir=%SERVER_JSON_DATA_OUTPATH% ^
    -x outputSaver.bin.cleanUpOutputDir=1 ^
    -x outputSaver.json.cleanUpOutputDir=1 ^
    -x outputSaver.cs-bin.cleanUpOutputDir=1

set "GEN_EXIT_CODE=%ERRORLEVEL%"

if not defined AUTO_CONTINUE pause

popd
endlocal & exit /b %GEN_EXIT_CODE%
