#!/usr/bin/env bash
# Compares what the README and the front page say about the clinic with what the program printed about it.
#
#   check-claims.sh clinic.txt
set -euo pipefail

printed="$(<"$1")"
cd "$(dirname "${BASH_SOURCE[0]}")/.."
wrong=0

# Puts the groups of a pattern into BASH_REMATCH. A run that does not have it cannot be compared.
find_in_run() {
  [[ "$printed" =~ $1 ]] || { echo "The program did not print: $1" >&2; exit 2; }
}

says() {
  if [[ "$(tr -s ' \n' ' ' <"$1")" != *"$2"* ]]; then
    echo "$1 should say: $2" >&2
    wrong=1
  fi
}

find_in_run '([0-9]+) of ([0-9]+) member ends joined'
says README.md "all $(sed -E 's/([0-9])([0-9]{3})$/\1,\2/' <<<"${BASH_REMATCH[1]}") ends"
find_in_run '([0-9]+) joints are taken as rigid'
says README.md "${BASH_REMATCH[1]} joints are taken as rigid"
find_in_run '([0-9]+) passed, ([0-9]+) failed, ([0-9]+) not fully checked; ([0-9]+) not checked at all'
count="${BASH_REMATCH[1]} members pass, ${BASH_REMATCH[2]} fail and ${BASH_REMATCH[3]} are only partly checked."
says README.md "$count **${BASH_REMATCH[4]} are not checked at all**"
says docs/site/index.html "$count ${BASH_REMATCH[4]}, most of them lattice joists, are not checked at all."

if grep -n "checks every member" README.md docs/site/index.html; then
  echo "It does not check every member." >&2
  wrong=1
fi
exit "$wrong"
