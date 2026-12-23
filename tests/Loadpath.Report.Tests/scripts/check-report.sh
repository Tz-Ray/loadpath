#!/usr/bin/env bash
# Lets LibreOffice recalculate reports and compares every formula cell with the value the program wrote.
#
#   check-report.sh [report.xlsx ...]
#
# Without arguments the sample reports of the test project are made and checked.
# Needs python3 and LibreOffice. SOFFICE names the program if it is not on the path.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

soffice="${SOFFICE:-$(command -v soffice || command -v libreoffice || true)}"
if [[ -z "$soffice" ]]; then
    echo "LibreOffice was not found, so nothing was checked." >&2
    exit 2
fi

if [[ $# -eq 0 ]]; then
    mkdir "$work/samples"
    LOADPATH_REPORT_SAMPLES="$work/samples" dotnet run --project "$here/.." -- -method '*.Leaves_samples_if_asked'
    set -- "$work"/samples/*.xlsx
fi

number=0
failed=0
for report in "$@"; do
    number=$((number + 1))
    folder="$work/$number"
    mkdir -p "$folder/out"

    # Without the stored values, a value in the converted file can only be one that LibreOffice worked out.
    python3 -I "$here/compare_values.py" strip "$report" "$folder/report.xlsx"

    # A profile of its own keeps this away from a LibreOffice that is already open.
    log="$folder/log.txt"
    if ! timeout "${LIMIT:-600}" "$soffice" "-env:UserInstallation=file://$work/profile" --headless --norestore \
        --convert-to xlsx --outdir "$folder/out" "$folder/report.xlsx" >"$log" 2>&1 || [[ ! -s "$folder/out/report.xlsx" ]]; then
        echo "$report: LibreOffice did not convert it." >&2
        cat "$log" >&2
        failed=1
        continue
    fi

    python3 -I "$here/compare_values.py" compare "$report" "$folder/out/report.xlsx" || failed=1
done

exit "$failed"
