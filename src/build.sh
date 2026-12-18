#!/bin/sh
# 用 Mono 编译（Linux/macOS 需先 apt install mono-devel）。在本文件所在目录运行。
set -e
OUT=${1:-DiceDare.exe}
mcs -target:winexe -out:"$OUT" -sdk:4.5 -codepage:utf8 -optimize+ -win32icon:app.ico \
  -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll -r:System.Security.dll \
  -resource:dice.txt,dice.txt -resource:overlay.html,overlay.html -resource:fonts.css,fonts.css \
  -resource:guide.html,guide.html -resource:zcool.ttf,zcool.ttf -resource:zcool.cmap,zcool.cmap \
  *.cs
# 自检：mono DiceDare.exe --self-test
