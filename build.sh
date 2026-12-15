#!/usr/bin/env bash
# Builds FM27CAPA.dll against the game's own .NET 6 runtime + BepInEx + interop assemblies.
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"
GAME="${FM27_DIR:-C:/Program Files (x86)/Steam/steamapps/common/Football Manager 27}"
CSC="${CSC:-C:/Program Files (x86)/Microsoft Visual Studio/2022/BuildTools/MSBuild/Current/Bin/Roslyn/csc.exe}"
RSP="$HERE/obj/refs.rsp"
OUT="${OUT:-$HERE/bin/FM27CAPA.dll}"   # OUT=... builds elsewhere (e.g. while install.ps1 waits to copy bin)
mkdir -p "$HERE/obj" "$HERE/bin"
: > "$RSP"
for f in System.Runtime System.Private.CoreLib System.Collections System.Linq System.Console System.Runtime.InteropServices System.Memory System.Text.RegularExpressions System.Diagnostics.Process System.ComponentModel.Primitives System.Net.Http System.Net.Primitives System.Private.Uri System.Security.Cryptography.Algorithms System.Security.Cryptography.Primitives System.IO.Compression netstandard; do
  [ -f "$GAME/dotnet/$f.dll" ] && echo "-r:\"$GAME/dotnet/$f.dll\"" >> "$RSP"
done
for f in BepInEx.Core BepInEx.Unity.IL2CPP BepInEx.Unity.Common Il2CppInterop.Runtime Il2CppInterop.Common 0Harmony; do
  echo "-r:\"$GAME/BepInEx/core/$f.dll\"" >> "$RSP"
done
for f in "$GAME"/BepInEx/interop/*.dll; do echo "-r:\"$f\"" >> "$RSP"; done
"$CSC" -nologo -noconfig -nostdlib -target:library -langversion:latest -optimize+ -unsafe -nullable:disable \
  -nowarn:CS1701,CS1702,CS0618,CS8632 -out:"$OUT" @"$RSP" "$HERE"/src/*.cs
echo "built $OUT"
