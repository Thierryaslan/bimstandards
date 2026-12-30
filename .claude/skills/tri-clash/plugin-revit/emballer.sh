#!/usr/bin/env bash
# Compile le plugin pour Revit 2023, 2024 et 2025, et fabrique le zip à installer.
#   ./emballer.sh [dossier-de-sortie]     (par défaut, le dossier assets/ du skill)
# Il faut le SDK .NET 8 de Microsoft (celui des dépôts Ubuntu n'a pas la partie Windows). Marche sous Windows et Linux.
set -euo pipefail
source=$(cd "$(dirname "$0")" && pwd)
sortie=${1:-$source/../assets}; mkdir -p "$sortie"; sortie=$(cd "$sortie" && pwd)
travail=$(mktemp -d); trap 'rm -rf "$travail"' EXIT
compiler() {
  mkdir -p "$travail/$1" "$travail/zip/$1/SyntheseTrous"
  cp "$source"/*.cs "$source"/*.csproj "$source"/icone.png "$travail/$1/"
  cd "$travail/$1"
  dotnet build SyntheseTrous.csproj -c Release -v q -p:Revit="$1" -o sortie > journal.txt 2>&1 || { cat journal.txt; return 1; }
  cp sortie/SyntheseTrous.dll "$source/onglet.txt" "$travail/zip/$1/SyntheseTrous/"
  cp "$source/SyntheseTrous.addin" "$travail/zip/$1/"
}
attentes=()
for revit in 2023 2024 2025; do compiler $revit & attentes+=($!); done
for a in "${attentes[@]}"; do wait "$a"; done
rm -f "$sortie/plugin-lister-les-trous.zip"
python3 -c 'import shutil, sys; shutil.make_archive(sys.argv[1], "zip", sys.argv[2])' "$sortie/plugin-lister-les-trous" "$travail/zip"
echo "$sortie/plugin-lister-les-trous.zip"
