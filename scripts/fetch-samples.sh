#!/usr/bin/env bash
# Downloads public IFC files into data/, which git ignores. Tests that need them are skipped without them.
# Every file is pinned to a commit and checked against its SHA-256, so a changed file is refused.
#
# Sources and licences (attribution is required for CC BY 4.0):
#   buildingSMART/Sample-Test-Files                           CC BY 4.0, (C) buildingSMART International Ltd.
#   buildingsmart-community/Community-Sample-Test-Files       CC BY 4.0; the clinic is to be cited as
#       BSI (2020) "Medical-Dental Test Files", buildingSMART International
#   andrewisen/bim-whale-ifc-samples                          MIT
set -euo pipefail

target="$(cd "$(dirname "$0")/.." && pwd)/data"
mkdir -p "$target"

official="https://raw.githubusercontent.com/buildingSMART/Sample-Test-Files/5030f652e85d3e679b392fcb38bfa3328d6d9f79"
# This repository keeps its files in Git LFS, which serves them from another host.
community="https://media.githubusercontent.com/media/buildingsmart-community/Community-Sample-Test-Files/9246c02f479e39f928ce11545f89c9b53023a932"
whale="https://raw.githubusercontent.com/andrewisen/bim-whale-ifc-samples/595fa90e3af7120d004fcb37a79d8657f1d1c9c2"
archive="$community/IFC%204.0.2.1%20(IFC%204)/ISO%20Spec%20archive"

failed=0

fetch() {
  local name="$1" sum="$2" url="$3"
  local file="$target/$name"
  if [[ -f "$file" ]] && echo "$sum  $file" | sha256sum --check --status; then
    echo "have     $name"
    return
  fi
  if ! curl --fail --silent --show-error --location --retry 3 --max-time 300 --output "$file.part" "$url"; then
    echo "FAILED   $name: download" >&2
    failed=1
  elif ! echo "$sum  $file.part" | sha256sum --check --status; then
    echo "REFUSED  $name: the checksum differs" >&2
    failed=1
  else
    mv "$file.part" "$file"
    echo "fetched  $name"
  fi
  rm -f "$file.part"
}

fetch Building-Structural-IFC2x3.ifc 25c09f1ea35dbf51e88b8829c423b9ce13a8264e69c620e932859772937aa25b \
  "$official/IFC%202.3.0.1%20(IFC%202x3%20TC1)/Simple-Scene/Building-Structural.ifc"
fetch Building-Structural-IFC4.ifc 903b5a005901397aa2b235daf6a60f46c099eae286cb01c815abf0a341707432 \
  "$official/IFC%204.0.2.1%20(IFC%204%20ADD2%20TC1)/Simple-Scene/Building-Structural.ifc"
fetch Building-Structural-IFC4x3.ifc db64895488aad4eab082c8292f5632145b0fc864c0642d4fe667404882bacf27 \
  "$official/IFC%204.3.2.0%20(IFC%204.3%20ADD2)/Simple-Scene/Building-Structural.ifc"
fetch Clinic_Structural.ifc 325287b375f154dc79504c4bbf67b40c501f458f23a8c4ba13b27171e00533d8 \
  "$community/IFC%202.3.0.1%20(IFC%202x3)/Medical-Dental%20Clinic/Clinic_Structural.ifc"
fetch beam-curved-i-shape-tessellated.ifc ed91a56ede6735c9202a9d258920b31ab4f7630eb4ce1e3ab690c85971380170 \
  "$archive/beam-curved-i-shape-tessellated.ifc"
fetch beam-extruded-solid.ifc bb64226a58cde416d91c3471b4f1a62ba41c22d756d1e69297a63b9482c76d1a \
  "$archive/beam-extruded-solid.ifc"
fetch beam-revolved-solid.ifc 5485c248d8ffcdd51413f2df9a98b46c603ea35f825e3d4eceb290ef2815a2ea \
  "$archive/beam-revolved-solid.ifc"
fetch beam-standard-case.ifc 856a51a9d110d9692800c1d25c374d714219ad470b67821f188c77efedbb46b6 \
  "$archive/beam-standard-case.ifc"
fetch beam-straight-i-shape-tessellated.ifc ee0572ac0121ee66e8977e0ba78e507134fc97bebe3b8891a1c26739c76e4ad7 \
  "$archive/beam-straight-i-shape-tessellated.ifc"
fetch beam-varying-cardinal-points.ifc 6671ec68e76d920be9a8dbca77fcd33bbe17db3960710aab9f3e5e021a796f46 \
  "$archive/beam-varying-cardinal-points.ifc"
fetch beam-varying-extrusion-paths.ifc 4415240580cc317dff9516a8fe1e7acbde037a3d36f815f7821e709997b6580b \
  "$archive/beam-varying-extrusion-paths.ifc"
fetch beam-varying-profiles.ifc 360de6744691e9bbf1a8afdcd33f2033ee727e4450b8ad0516413dc84e1ecd78 \
  "$archive/beam-varying-profiles.ifc"
fetch column-extruded-solid.ifc 30718ce859211ad0d73ffa6063d57cdaba139cd0fa6c93f6982432eb5bb41b65 \
  "$archive/column-extruded-solid.ifc"
fetch column-straight-rectangle-tessellation.ifc 9f5837d319094e435cc0ad2a2f759f63309c74d71526ce964e752679279b4242 \
  "$archive/column-straight-rectangle-tessellation.ifc"
fetch structural-curve-member.ifc fcb6f82782f423e7376467d042534d74fd79c309c64ccf797a782d46564760ec \
  "$archive/structural-curve-member.ifc"
fetch TallBuilding.ifc 9f180a7148bb7bcf43dd80800068553f1c8b189ebe0dc84b6c498061832960d1 \
  "$whale/TallBuilding/IFC/TallBuilding.ifc"
fetch LargeBuilding.ifc 102f8123f85eae5e237d7f6a9dcbc364bd5f1c0cfb94b40a7eeb2d7eac9bb725 \
  "$whale/LargeBuilding/IFC/LargeBuilding.ifc"
fetch AdvancedProject.ifc 86b068a7ca6947e398c1daaa8bede9d31048c3990adc308429faeb56ee01db94 \
  "$whale/AdvancedProject/IFC/AdvancedProject.ifc"

exit "$failed"
