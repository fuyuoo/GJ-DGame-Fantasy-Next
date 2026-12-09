@echo off
call "%~dp0GenerateTool_Binary\gen_bin_all_lazyload.bat"
exit /b %ERRORLEVEL%
