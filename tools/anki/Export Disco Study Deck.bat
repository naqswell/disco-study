@echo off
rem Double-click on Windows to build disco-study.apkg + disco-study.csv from your saved
rem Disco Study cards. Optional arguments are passed straight to export_anki.py:
rem   Export Disco Study Deck.bat [WORDS_JSON] [--out DIR] [--deck NAME]
rem Without arguments it uses the default Steam install (or %DISCO_WORDS% when set) and
rem writes the export next to words.json.
python "%~dp0export_anki.py" %*
echo.
if errorlevel 1 (
    echo Export failed. See the message above.
) else (
    echo Done. Import disco-study.apkg into Anki if you have not already.
)
pause
