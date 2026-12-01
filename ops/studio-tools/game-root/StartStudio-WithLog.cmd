@echo off
title KKS Studio Live Log
chcp 65001 >nul
py -3 -X utf8 "%~dp0scripts\studio_log_console.py" --game "%~dp0."
