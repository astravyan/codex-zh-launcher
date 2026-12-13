# 构建最小化 Codex 汉化启动器（git-bash/bash 侧脚本，调用 Windows csc.exe）
# 注意：git-bash 的 MSYS 路径转换会把参数里的 "/src/..." 段误当 Unix 根路径剥离，
# 所以给 csc.exe 的所有文件/资源参数一律用反斜杠 Windows 路径。
set -euo pipefail

ROOT_W="$(cygpath -w "$(cd "$(dirname "$0")" && pwd)")"
SRC_W="$ROOT_W\\src"
SHARED_W="$ROOT_W\\shared"
OUT_W="$ROOT_W\\dist\\Codex-Zh-Launcher-Min-x64.exe"
mkdir -p "$(dirname "$0")/dist"

FRAMEWORK="C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319"
CSC="$FRAMEWORK\\csc.exe"

refs=""
for r in System.dll System.Core.dll System.Net.Http.dll System.Web.Extensions.dll \
         System.Xml.dll System.Xml.Linq.dll ; do
  refs="$refs /reference:$FRAMEWORK\\$r"
done

resources=""
for r in app-services-script.js locale-verification.js i18n-bootstrap.js \
          locale-script.js menu-script.js menu-translations.json ; do
  resources="$resources /resource:$SHARED_W\\$r,CodexZhLauncher.Shared.$r"
done

# 源文件：枚举 src 下 .cs，转反斜杠
sources=""
for f in "$(dirname "$0")"/src/*.cs; do
  win="$(cygpath -w "$f")"
  sources="$sources $win"
done

# shellcheck disable=SC2086
"$CSC" /nologo /target:winexe /platform:x64 /utf8output /codepage:65001 \
  /optimize+ /debug- \
  /win32manifest:"$SRC_W\\app.manifest" \
  /out:"$OUT_W" \
  $refs $resources $sources

if [ ! -f "$(cygpath -u "$OUT_W")" ]; then
  echo "csc produced no output" >&2
  exit 1
fi

echo "Built: $OUT_W"
ls -la "$(cygpath -u "$OUT_W")"
