@echo off
rem Collect a read-only environment/process inventory for support. Run it while
rem CST / HFSS / FEKO is solving, then send back the newest file in diagnostics.
start /wait "" "%~dp0SimTaskWidget.exe" --inspect 30
start "" "%~dp0diagnostics"
