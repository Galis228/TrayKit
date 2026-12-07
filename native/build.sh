#!/bin/sh
# Сборка TrayKitTap.dll на Linux (mingw-w64). Готовая библиотека лежит в репозитории.
cd "$(dirname "$0")"
x86_64-w64-mingw32-g++ -std=c++17 -O2 -shared -static -s -Wall -o TrayKitTap.dll TrayKitTap.cpp TrayKitTap.def -lole32 -loleaut32 -luuid -lgdi32 -luser32 -ldwmapi
