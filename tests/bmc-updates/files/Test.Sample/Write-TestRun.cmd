@echo off
rem Harmless test for BMC: adds one line to runs.txt on this PC and changes nothing else.
set "TestFolder=%SystemDrive%\Program Files\PackagingTest"
set "Content="
set /p Content=<"%~dp0content.txt"
if not defined Content exit /b 1
if not exist "%TestFolder%" mkdir "%TestFolder%"
>>"%TestFolder%\runs.txt" echo %DATE% %TIME% content %Content%
exit /b %ERRORLEVEL%
