# Research notes

Compiled December 2026. Scope: see [charter.md](charter.md).

**How to read the marks**

| Mark | Meaning |
|---|---|
| R | Read on the linked page |
| D | Derived in closed form, or recomputed with a small independent stiffness-method script written for these notes (not part of this repository) |
| S | Seen only in a search-result excerpt; open the page before relying on it |
| G | General knowledge, not checked on a page for these notes |
| ? | Not confirmed |

---

## 1. Verification problems

All problems are linear elastic. "Lumped" means translational nodal masses only. Unless noted, ignore shear deformation.

### 1.1 Overview

| ID | Problem | Tests | Independent check for these notes |
|---|---|---|---|
| V1 | Closed-form beams, L-bent, Euler columns | element, torsion, buckling | D, exact |
| V2 | Six-node rigid frame (Logan 5.30) | 2-D statics, or 3-D by rotating it | reproduced to all published digits |
| V3 | Gabled portal, 4 load cases (code_aster SSLL14) | sloped members, distributed load, nodal moment | reproduced to 6 digits |
| V4 | Portal with settlement and support rotation (SAP2000 1-005) | prescribed displacements | reproduced in closed form |
| V5 | Pyramid frame (Frame3DD example B) | true 3-D statics, self-weight | reproduced to 5 digits |
| V6 | AISC 360 Commentary Case 1 and Case 2 | P-delta, P-Delta | reproduced within 0.4 % |
| V7 | Fixed-base portal: sway and non-sway buckling | frame buckling | reproduced within 0.1 % |
| V8 | Seven-storey, two-bay frame (SAP2000 1-022) | statics, 7 periods, rigid floors | reproduced to all published digits |
| V9 | Bathe and Wilson ten-bay, nine-storey frame | larger eigenproblem | reproduced to 6 digits |
| V10 | ASME 3-D pipe frame, 24 modes | 3-D modal, torsion, shear flexibility | reproduced to 0.001 Hz |
| V11 | NAFEMS FV2 double cross | repeated eigenvalues | closed form reproduced |
| V12 | 22 planar steel frames (Ziemian and Ziemian) | second-order at frame scale | not reproduced; geometry is in the dataset |

### 1.2 V1: closed forms (D)

| Case | Expected |
|---|---|
| Cantilever, tip load P | tip deflection `PL^3/(3EI)`; add `PL/(G As)` with shear |
| Simply supported, uniform w | `5wL^4/(384EI)`, moment `wL^2/8` |
| Right-angle bent in plan: leg `a` fixed at the root, leg `b` at 90 degrees, tip load P normal to the plane | `P a^3/(3EI) + P b^3/(3EI) + P a b^2/(GJ)` |
| Numeric instance: a = 3 m, b = 2 m, P = 10 kN, E = 200 GPa, G = 77 GPa, I = 8e-6 m4, J = 16e-6 m4 | 0.170319 m; root bending moment 30 kN·m, root torque 20 kN·m |
| Cantilever frequencies | `f_n = beta_n^2/(2 pi L^2) sqrt(EI/(rho A))`, beta = 1.875104, 4.694091, 7.854757 |
| Numeric instance: L = 20 m, E = 200 GPa, I = 8.33e-6 m4, A = 0.01 m2, rho = 7800 kg/m3 | 0.20446, 1.28131, 3.58770 Hz |

Beta values and the numeric cantilever are used by the [Pynite modal test](https://raw.githubusercontent.com/JWock82/PyNite/main/Testing/test_modal_analysis.py) (R; that test accepts 5 %).

Euler column, `Pcr = c * pi^2 EI/L^2`. Convergence with cubic elements and consistent geometric stiffness (D). These are useful as regression values, because the discretisation error itself is predictable:

| Ends | exact c | 1 element | 2 | 4 | 8 |
|---|---|---|---|---|---|
| pinned-pinned | 1 | 1.21585 | 1.00752 | 1.00051 | 1.00003 |
| fixed-fixed | 4 | none | 4.05285 | 4.03009 | 4.00205 |
| fixed-pinned | 2.0457 | 3.03964 | 2.09824 | 2.04995 | 2.04603 |
| fixed-free | 0.25 | 0.25188 | 0.25013 | 0.25001 | 0.25000 |

Published numeric column: W10x45, I = 248 in4, E = 29,730 ksi, L = 30 ft, pinned both ends, P = 160 kip. Buckling factor 3.509 by hand, 3.50977 from STAAD.Pro. [Bentley](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v2024/en/topics/Verification/07%20Nonlinear%20Analysis/v-stpst_Buckling_Analysis_1.html) (R)

### 1.3 V2: six-node rigid frame

Source: [Pynite test, citing Logan problem 5.30](https://raw.githubusercontent.com/JWock82/PyNite/main/Testing/test_2D_frames.py) (R). Units kip, in.

| Item | Data |
|---|---|
| Nodes | N1 (0,0), N2 (0,360), N3 (180,480), N4 (420,480), N5 (600,360), N6 (600,0) |
| Members | N1-N2-N3-N4-N5-N6, all alike |
| Properties | E = 30,000 ksi, A = 12 in2, I (in plane) = 200 in4 |
| Supports | N1 and N6 fixed |
| Loads | 30 kip downward at N3 and at N4 |

| Result | Expected |
|---|---|
| N1 reactions | Fx = 11.6877 kip, Fy = 30 kip, M = -1810.0745 kip·in |
| N6 reactions | Fx = -11.6877 kip, Fy = 30 kip, M = +1810.0745 kip·in |
| N3 and N4 | vertical displacement -6.666757 in, rotation magnitude 0.032 rad |

Source tolerance: 0.5 % on the ratio. Run it in the XY, YZ and an arbitrarily rotated plane; results must be invariant.

### 1.4 V3: gabled portal (SSLL14)

Source: [code_aster V3.01.014, in French](https://ericca.uqtr.ca/fr13.6/man_v/v3/v3.01.014.pdf) (R). SI units. The reference is analytical and includes bending energy only, so give the members a very large axial area.

| Item | Data |
|---|---|
| Nodes | A (0,0), D (0,8), C (10,12) ridge, E (20,8), B (20,0), in m |
| E | 2.1e11 Pa |
| I | columns AD and EB 5.0e-4 m4; rafters DC and CE 2.5e-4 m4 |
| Supports | A and B pinned |

| Load case | Dx at C (m) | Dy at C (m) | \|M\| at C (N·m) | \|Fx\| at A (N) | Fy at A (N) |
|---|---|---|---|---|---|
| p: 3000 N/m downward per metre of member length on DC | 0.0110476 | -0.012422374 | 18672.994 | 5175.37 | 24233.24 |
| F1: 20,000 N downward at C | 0 | -0.01497330 | 41422.161 | 4881.487 | 10000 |
| F2: 10,000 N in -X at D | -0.03000956 | -0.00299466 | 8284.432 | 5976.297 | 4000 |
| M: -100,000 N·m at D | 0.0273532 | -0.001215646 | 4916.724 | 4576.394 | -5000 |

Notes (D):
- The load table on page 2 reads as 2000 N for F1 in the extracted text. The annex says 20,000 N, and only 20,000 N reproduces the results.
- The sign of Fy in the last row comes from the recomputation; the extracted source shows 5000 without a sign.
- The source states no tolerance. Suggested: 1e-5 relative.

### 1.5 V4: support displacement

Source: [NRC-hosted SAP2000 validation report, example 1-005](https://www.nrc.gov/docs/ml0630/ml063050178.pdf) (R). Units kip, in.

Portal with joints 1 (0,0), 2 (0,144), 3 (144,144), 4 (144,0). E = 29,000 ksi, A = 144 in2, I = 1728 in4. The support types are only drawn in the figure. The numbers are reproduced with joint 1 fixed and joint 4 supported vertically only (D).

| Case | Vertical reaction at 1 | Moment at 1 | Source difference |
|---|---|---|---|
| A: vertical settlement of 0.5 in at joint 4 | 6.293 (SAP2000: 6.290) | 906.25 | 0.05 % |
| C: support rotation of 0.01 rad at joint 1 | 18.125 (18.120) | 2610 | 0.03 % |

Closed form (D): `V = 3 EI delta/(4 L^3)`, with `delta = 0.5` in, or `0.01 L`, and `M = V L`. These formulas ignore axial shortening. With the real A in the columns the exact values are 6.288 and 18.109 kip (D), 0.09 % lower, so either set A very large or accept 0.1 %. Case B (spring support) is left out because the spring stiffness is not legible in the text.

### 1.6 V5: 3-D pyramid frame

Sources: [input](https://raw.githubusercontent.com/hpgavin/frame3dd/main/examples/exB.3dd), [output](https://raw.githubusercontent.com/hpgavin/frame3dd/main/examples/exB_out.CSV) (R). This is a program-to-program comparison, not a closed form. Units N, mm, tonne.

| Item | Data |
|---|---|
| Nodes | 1 (0,0,1000); 2 (-1200,-900,0); 3 (1200,-900,0); 4 (1200,900,0); 5 (-1200,900,0) |
| Members | 2-1, 1-3, 1-4, 5-1 |
| Properties | A = 36, shear areas 20 and 20, J = 1000, Iy = Iz = 492 (mm units), E = 200,000 MPa, G = 79,300 MPa, density 7.85e-9 t/mm3 |
| Supports | nodes 2 to 5 fixed |
| Load case 1 | node 1: Fx = 100, Fy = -200, Fz = -100 N, plus self-weight at 9806.33 mm/s2 in -Z |
| Options | shear deformation on, geometric stiffness on |

| Load case 1 result | Expected |
|---|---|
| Node 1 displacement (mm) | 1.41273e-2, -5.02285e-2, -2.23738e-2 |
| Node 1 rotation (rad) | 3.74498e-5, 8.66600e-6, 7.77e-8 |
| Reactions (N), node 2 | 74.6533, 55.9935, 64.7149 |
| node 3 | -124.653, 93.4902, 106.381 |
| node 4 | 8.66722, 6.50878, -4.72408 |
| node 5 | -58.6674, 44.0075, -46.3880 |

Recomputed: displacements agree to all digits shown, the first rotation to 5 digits, the second to 0.15 % (D). With geometric stiffness off, the rotations become 3.587e-5 and 8.140e-6, so this case also detects a missing geometric term. The input file has two more load cases (distributed, thermal, member point loads) with full output. Frame3DD is GPL-3.0: use the numbers, do not copy its files.

### 1.7 V6: AISC second-order benchmarks

Numbers: Commentary to ANSI/AISC 360-16, Figures C-C2.2 and C-C2.3, read in a [university-hosted copy](https://user.eng.umd.edu/~ccfu/ref/a360-16-spec-and-commentary.pdf) (R), because aisc.org refuses automated access. Member data: [Pynite test](https://raw.githubusercontent.com/JWock82/PyNite/main/Testing/test_AISC_PDelta_benchmarks.py) (R).

W14x48, major axis: E = 29,000 ksi, G = 11,200 ksi, I = 484 in4, A = 14.1 in2, L = 28 ft.

- **Case 1**: simply supported, uniform transverse load 0.200 kip/ft, axial compression P. Compare moment and deflection at mid-span.
- **Case 2**: fixed base, free top, 1 kip lateral load at the top, axial compression P. Compare base moment and tip deflection.

| Case | P (kip) | M with shear | Defl. with shear | M without shear | Defl. without shear |
|---|---|---|---|---|---|
| 1 | 0 | 235 | 0.202 | 235 | 0.197 |
| 1 | 150 | 270 | 0.230 | 269 | 0.224 |
| 1 | 300 | 316 | 0.269 | 313 | 0.261 |
| 1 | 450 | 380 | 0.322 | 375 | 0.311 |
| 2 | 0 | 336 | 0.907 | 336 | 0.901 |
| 2 | 100 | 470 | 1.34 | 469 | 1.33 |
| 2 | 150 | 601 | 1.77 | 598 | 1.75 |
| 2 | 200 | 856 | 2.60 | 848 | 2.56 |

Moments in kip·in, deflections in inches. Source tolerance: 3 % on moments and 5 % on deflections, at every load level.

Exact solution without shear (D), better than the rounded table as a test target. With `k = sqrt(P/EI)`:

| Case | Moment | Deflection | At the highest P |
|---|---|---|---|
| 1 | `(w/k^2)(sec(kL/2) - 1)` | `(M - wL^2/8)/P` | 375.41, 0.3116 |
| 2 | `H tan(kL)/k` | `(M - HL)/P` | 848.98, 2.5649 |

Intermediate exact values: Case 1 at 150 and 300 kip: 268.89, 0.2246 and 313.52, 0.2611. Case 2 at 100 and 150 kip: 469.07, 1.3307 and 598.65, 1.7510.

With shear, a shear area of 4.692 in2 (depth times web thickness, an assumption) gives 380.6, 0.3231 and 857.9, 2.6095, within 0.4 % of the table (D). One cubic element per member is within 1 % for Case 2; Case 1 needs at least two to have a mid-span node, and two give 374.8, 0.310 (D).

Independent formulas for the same two situations, with 0.5 % tolerance and a W14x176 (E = 29,500 ksi, A = 51.7 in2, I = 2150 in4, L = 196 in, H = 10 kip), are in the [OpenSees verification script](https://raw.githubusercontent.com/OpenSees/OpenSees/master/EXAMPLES/verification/AISC25.tcl) (R).

**Stretch target: twist.** The same Commentary, Table C-A-1.1, gives a W18x65 of 20 ft span under axial load, transverse load and an L/1000 out-of-plane bow, with member twist included (R). An ordinary 12-degree-of-freedom element reproduces only the in-plane rows. In-plane row for P = 75 kip and 3 kip/ft, with E reduced to 0.8E and no shear deformation: 1833 kip·in and 0.443 in (R). The Case 1 formula with I = 1070 in4 (G) gives 1833.2 and 0.4429 (D). Take the twist rows from the page itself: the table layout did not survive text extraction.

### 1.8 V7: portal buckling

Source: [SAP2000 verification manual, example 18, uploaded copy](https://www.slideshare.net/slideshow/sap-example/50651431) (R for results). Dimensions appear only in a figure. The data below were inferred by matching all published first-order results (D).

Fixed-base portal: height 100 in, span 100 in, all members I = 1/12 in4, E = 29e6 psi, axially rigid.

| Quantity | Published | Recomputed |
|---|---|---|
| Sway buckling load per column | 1784 lb | 1783.3 lb |
| Symmetric non-sway buckling load per column | 6082 lb | 6086.8 lb (8 elements per member) |
| 1000 lb at beam mid-span, first order: base moment, top moment, shear | 4166.7, 8333.3, 125.0 | same |
| 1000 lb at 25 in from the left, first order: sway | 1.385 in | 1.3855 in |
| same: moments at left base, left top, right top, right base | 2455.4, 6919.6, 5580.4, 3794.6 lb·in | same |

Closed form (D): for equal members with span equal to height, `Pcr = x^2 EI/h^2` per column, with x the root of `x/tan(x) = -6`: x = 2.71646, `Pcr = 7.3792 EI/h^2`. With pinned bases, `x tan(x) = 6`: x = 1.34955, `Pcr = 1.8213 EI/h^2`.

**Do not use the published P-Delta columns of this example.** The recomputation differs from them by up to about 2 %. For the central load, the "theoretical" value is matched only if the softening of the beam under its own compression is kept but the amplification of its fixed-end moments is dropped (D).

### 1.9 V8: seven-storey frame

Sources: [OpenSees script](https://raw.githubusercontent.com/OpenSees/OpenSees/master/EXAMPLES/verification/PortalFrame2d.tcl), [NRC report, example 1-022](https://www.nrc.gov/docs/ml0630/ml063050178.pdf) (R). Units kip, in, s. The script comments say feet; the values are inches.

| Item | Data |
|---|---|
| Columns at x | 0, 360, 720 in, fixed at the base |
| Storey heights | 162, 162, then five of 156 in |
| E | 29,500 ksi |
| Beams, storeys 1 to 7 | W24x160 (2), W24x130 (2), W24x110 (3) |
| Outer columns | W14x246 (3), W14x211 (2), W14x176 (2) |
| Inner columns | W14x287 (3), W14x246 (2), W14x211 (2) |
| Lateral loads at left joints, floors 1 to 7 | 2.5, 5, 7.5, 10, 12.5, 15, 20 kip |
| Mass | 0.49 kip·s2/in per floor, horizontal only |
| Constraint | equal horizontal displacement at each floor |

| Section | A (in2) | I (in4) | Section | A (in2) | I (in4) |
|---|---|---|---|---|---|
| W14x176 | 51.7 | 2150 | W24x110 | 32.5 | 3330 |
| W14x211 | 62.1 | 2670 | W24x130 | 38.3 | 4020 |
| W14x246 | 72.3 | 3230 | W24x160 | 47.1 | 5120 |
| W14x287 | 84.4 | 3910 | | | |

| Result | Expected | Script tolerance (absolute) |
|---|---|---|
| Periods 1 to 7 (s) | 1.2732, 0.4313, 0.2420, 0.1602, 0.1190, 0.0951, 0.0795 | 9.99e-5 |
| Top displacement | 1.45076 in | 9.99e-6 |
| Axial force, bottom left column | 69.99 kip | 9.99e-3 |
| Base moment, bottom left column | 2324.68 kip·in | 9.99e-3 |

The floor constraint matters: without it the recomputation gives 1.4554 in, and the seventh period becomes 0.0855 s (D).

### 1.10 V9: Bathe and Wilson frame

Source: [OpenSees script](https://raw.githubusercontent.com/OpenSees/OpenSees/master/EXAMPLES/verification/EigenFrame.tcl) (R). Units kip, ft, s.

Ten bays of 20 ft and nine storeys of 10 ft, fixed bases. All members: E = 432,000 ksf, A = 3 ft2, I = 1 ft4, mass per length 3 (a comment in the script says 4; 3 is what works), lumped to translations.

| Eigenvalue (rad2/s2) | Published | Recomputed | Script tolerance |
|---|---|---|---|
| 1 | 0.589541 | 0.589541 | 9.99e-6 |
| 2 | 5.52696 (Bathe and Wilson: 5.52695) | 5.526956 | 9.99e-6 |
| 3 | 16.5879 (16.5878) | 16.58787 | 9.99e-5 |

### 1.11 V10: ASME 3-D frame

Source: [Bentley STAAD.Pro verification page](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v20/en/GUID-7C2F4298-319E-40A3-A056-89E64C4C6402.html) (R). Units lb, in, s (one label on the page says feet).

| Nodes | x, y, z |
|---|---|
| 1, 2, 3, 4 | (0,0,0), (27.25,0,0), (0,10,0), (27.25,10,0) |
| 5, 6, 7, 8 | (0,18.625,0), (8.625,18.625,0), (18.625,18.625,0), (27.25,18.625,0) |
| 9, 10 | (0,18.625,8.625), (27.25,18.625,8.625) |
| 11 to 18 | nodes 1 to 8 repeated at z = 17.25 |

| Item | Data |
|---|---|
| Members | 1-3, 2-4, 3-5, 4-8, 5-6, 6-7, 7-8, 5-9, 8-10, 9-15, 10-18, 11-13, 12-14, 13-15, 14-18, 15-16, 16-17, 17-18 |
| Section | A = 1.074532, Iy = Iz = 0.665747, J = 1.331494, shear areas 0.538985 |
| Material | E = 2.79e7 psi, nu = 0.3 |
| Supports | 1, 2, 11, 12 fixed |
| Nodal weights, all three directions | 9.7973 lb at 5, 8, 15, 18; 3.4517 lb at 3, 4, 6, 7, 9, 10, 13, 14, 16, 17 |

Frequencies in Hz. Use the STAAD column: the older ANSYS and EASE2 references used Guyan reduction from 42 to 24 freedoms, so they differ increasingly in higher modes.

| Mode | STAAD | ANSYS | Mode | STAAD | ANSYS | Mode | STAAD | ANSYS |
|---|---|---|---|---|---|---|---|---|
| 1 | 111.236 | 111.52 | 9 | 733.589 | 735.70 | 17 | 964.012 | 971.15 |
| 2 | 115.801 | 115.95 | 10 | 758.563 | 762.32 | 18 | 967.267 | 976.92 |
| 3 | 137.169 | 137.60 | 11 | 851.354 | 852.57 | 19 | 981.536 | 1012.2 |
| 4 | 215.799 | 218.02 | 12 | 892.281 | 894.08 | 20 | 1009.256 | 1028.4 |
| 5 | 404.270 | 404.23 | 13 | 893.060 | 910.21 | 21 | 1070.562 | 1123.6 |
| 6 | 422.642 | 422.70 | 14 | 910.829 | 916.98 | 22 | 1123.161 | 1134.5 |
| 7 | 451.599 | 451.72 | 15 | 932.286 | 940.02 | 23 | 1149.368 | 1164.1 |
| 8 | 549.012 | 553.99 | 16 | 956.391 | 959.98 | 24 | 1199.882 | 1216.7 |

With g = 386.09 in/s2, all 24 STAAD values are reproduced to 0.001 Hz (D). Without shear flexibility, mode 1 becomes 115.94 Hz, so this case verifies the shear term. The source gives no tolerance; suggested 1e-4 relative.

### 1.12 V11: NAFEMS FV2

Sources: [Altair](https://help.altair.com/hwsolvers/os/topics/solvers/os/pin_ended_double_cross_fv2_r.htm) (R for frequencies, material and supports); [Autodesk](https://help.autodesk.com/cloudhelp/ENU/Fusion-Simulate/files/GUID-1B36CACE-A2BB-4202-9042-2D44E42C6284.htm) (S for the dimensions).

Eight arms at 45 degrees in one plane, each 5 m, rigidly joined at the centre and pinned at the outer ends. Square section 0.125 m, E = 200 GPa, density 8000 kg/m3, in-plane motion only, four elements per arm.

| Modes | Target (Hz) | Closed form (D), k = `(h/sqrt(12)) sqrt(E/rho)/(2 pi L^2)` | Recomputed with 4 / 8 consistent-mass elements per arm |
|---|---|---|---|
| 1 | 11.336 | `pi^2 k` = 11.3362 | 11.339 / 11.336 |
| 2 to 8 | 17.709 | `3.926602^2 k` = 17.7094 | 17.692 (two), 17.721 (five) / 17.681, 17.710 |
| 9 | 45.345 | `(2 pi)^2 k` = 45.3450 | 45.524 / 45.357 |
| 10 to 16 | 57.390 | `7.068583^2 k` = 57.3897 | 57.427, 57.748 / 57.098, 57.414 |

Modes 2 and 3 fall slightly below target because the arms are not axially rigid. The value of the case is the cluster of seven nearly equal eigenvalues, which an eigensolver can easily miss.

### 1.13 V12: frame-scale second-order set

22 planar steel frames with geometry, loads, MASTAN2 models, spreadsheets of nodes and results. [Mendeley Data, CC BY 4.0](https://data.mendeley.com/datasets/39sjhchwtx/1) (R), described in an [open-access article](https://pmc.ncbi.nlm.nih.gov/articles/PMC8637320) (R). The dataset itself has not been opened.

Reference method: four elements per member, H/500 out-of-plumb, 0.8E, second-order elastic with step size 0.001. Critical load ratios from [the companion paper](https://files.ssrcweb.org/proceedings/2022/Ziemian_Beedle_Paper_2022.pdf) (R):

| Frames | Critical load ratio, in order |
|---|---|
| 1 to 8 | 7.86, 6.02, 1.39, 1.19, 3.41, 5.73, 6.35, 2.36 |
| 9 to 16 | 2.62, 1.31, 4.34, 6.97, 6.14, 3.69, 2.67, 2.27 |
| 17 to 22 | 4.88, 6.85, 5.68, 5.85, 6.65, 6.39 |

Frames 3, 4 and 10 are very sensitive (ratio below 1.4) and make the hardest tests.

### 1.14 Considered and set aside

| Problem | Reason |
|---|---|
| [STAAD ten-storey P-Delta](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v2024/en/topics/Verification/07%20Nonlinear%20Analysis/v-stpst_Static_Nonlin_01.html) (R) | 1.7 % apart from its own reference (8.508 against 8.653 in) |
| [STAAD single-column P-Delta](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v2024/en/topics/Verification/07%20Nonlinear%20Analysis/v-stpst_PDelta_Analysis_Single_Column.html) (R) | reference is only the first P-Delta iteration: 736.72 kip·in against about 737.2 exact (D) |
| [3-D hexagonal dome](https://files.ssrcweb.org/proceedings/2022/Titus_et_al_SSRC_2022.pdf) (R) | results only as a graph; section data not found |
| [Right-angle frame, NAFEMS 3DNLG-3](https://ceae-server.colorado.edu/v2016/books/bmk/ch04s10anf86.html) (R) | dimensions missing from the text; large rotations are out of scope |

A 3-D frame buckling problem with full data and a published number was **not found**. Until one is, use V7 rotated into other planes and columns with different Iy and Iz.

---

## 2. Sample IFC files

`scripts/fetch-samples.sh` downloads the files of 2.1. Those of 2.2 were not opened, so their contents are as described by the source. Attribution is required for CC BY 4.0.

### 2.1 Usable

| File | Size (bytes) | Schema | Licence | Page |
|---|---|---|---|---|
| Building-Structural.ifc | 109,012 | IFC2x3 | CC BY 4.0 | [buildingSMART Sample-Test-Files](https://github.com/buildingSMART/Sample-Test-Files) ([licence](https://raw.githubusercontent.com/buildingSMART/Sample-Test-Files/main/LICENSE), [listing](https://api.github.com/repos/buildingSMART/Sample-Test-Files/git/trees/main?recursive=1)) (R) |
| Building-Structural.ifc | 185,185 | IFC4 ADD2 TC1 | same | same, `Simple-Scene` folder (R) |
| Building-Structural.ifc | 185,139 | IFC4.3 ADD2 | same | same (R) |
| Clinic_Structural.ifc | 19,058,175 | IFC2x3 | CC BY 4.0 | [Medical-Dental Clinic](https://github.com/buildingsmart-community/Community-Sample-Test-Files) ([licence note](https://raw.githubusercontent.com/buildingsmart-community/Community-Sample-Test-Files/main/IFC%202.3.0.1%20(IFC%202x3)/Medical-Dental%20Clinic/README.md)); needs Git LFS (R) |
| beam-varying-cardinal-points, beam-varying-profiles, beam-varying-extrusion-paths, beam-extruded-solid, column-extruded-solid, structural-curve-member | ? | IFC4 | CC BY 4.0 per repository README | same repository, `IFC 4.0.2.1 (IFC 4)/ISO Spec archive` (R) |
| TallBuilding.ifc, LargeBuilding.ifc, AdvancedProject.ifc | 616,509; 1,292,595; 44,337,371 | ? | [MIT](https://raw.githubusercontent.com/andrewisen/bim-whale-ifc-samples/main/LICENSE) | [bim-whale-ifc-samples](https://github.com/andrewisen/bim-whale-ifc-samples) (R); dummy data. The first two have no beams or columns that the reader finds |

Start with the three Building-Structural files (one building, three schemas), then the cardinal-point file, then the clinic. The clinic has a steel frame: 933 members, of which 461 are lattice joists that are given only as a surface.

### 2.2 Interesting, but licence unclear or restrictive

| File or set | Why interesting | Problem |
|---|---|---|
| [IfcOpenShell/analysis-models](https://github.com/IfcOpenShell/analysis-models): building_02.ifc (2,011,519) and building_02_connected.ifc (3,752,386), portal_01.ifc (15,353) | the last two names suggest a before-and-after pair for connectivity (?) | no licence file in the [listing](https://api.github.com/repos/IfcOpenShell/analysis-models/git/trees/master?recursive=1) (R); ask the authors |
| [Schependomlaan](https://github.com/buildingsmart-community/Community-Sample-Test-Files), including a steel subcontractor model | real project with separate trade models | repository says CC BY 4.0 for contributions (R); the original notice speaks of scientific and academic use (S) |
| [aisc_sculpture_param.ifc](https://downloads.steptools.com/docs/stpfiles/ifc/), 314 KB, IFC2x3, from NIST | small all-steel model with swept solids | page states no licence (R) |
| [viktor-platform samples](https://github.com/viktor-platform/ifc-sample-models) | mixed steel, concrete and timber | no licence stated (R) |
| [Purdue object dataset](https://purr.purdue.edu/publications/3832) | 790 labelled beams, 412 columns | CC BY-NC 4.0 (R) |
| [opensourceBIM/ifc-files](https://github.com/ezhangle/ifc-files) | broad collection | CC BY-ND 4.0 (S) |

Do not commit third-party models. Fetch them by script with a checksum, and commit small IFC files written for this project.

---

## 3. The IFC side

### 3.1 What matters for a frame

| Need | Entities | Notes |
|---|---|---|
| Members | `IfcColumn`, `IfcBeam`, `IfcMember`, their types | `PredefinedType` may sit on the type instead of the occurrence ([IfcColumn](https://standards.buildingsmart.org/IFC/DEV/IFC4_3/HTML/lexical/IfcColumn.html)) (R) |
| Position | `IfcLocalPlacement` chain, `IfcAxis2Placement3D`, also `IfcGridPlacement` | placements nest and must be multiplied out (G) |
| Axis | `Axis` representation: two-point polyline or trimmed line on the object z-axis | the axis gives the system length and may extend beyond the body ([IfcBeam](https://standards.buildingsmart.org/IFC/RELEASE/IFC4/ADD2_TC1/HTML/schema/ifcsharedbldgelements/lexical/ifcbeam.htm)) (R) |
| Body | `IfcExtrudedAreaSolid`, revolved and tapered solids, clipping by half-spaces | Brep-only bodies are allowed, and then no profile is implied (R, same page) |
| Section | `IfcIShapeProfileDef`, `IfcRectangleProfileDef`, hollow, L, U, T, circular; `IfcArbitraryClosedProfileDef` as fallback | through [`IfcMaterialProfileSetUsage`](https://standards.buildingsmart.org/IFC/DEV/IFC4_3/HTML/lexical/IfcMaterialProfileSetUsage.html) (R) or the solid's swept area (G) |
| Offset of section from axis | `CardinalPoint` | optional; 1 to 9 on the bounding box, 10 centroid, 15 shear centre, up to 20 ([list](https://standards.buildingsmart.org/IFC/DEV/IFC4_3/HTML/lexical/IfcCardinalPointReference.html)) (R) |
| Material | `IfcRelAssociatesMaterial`, `IfcMaterial`, profile sets, property sets | may be attached to the type (R, IfcBeam page) |
| Units | `IfcUnitAssignment` on the project | convert everything once, at read time (G) |
| Physical connections | [`IfcRelConnectsElements`](https://standards.buildingsmart.org/IFC/DEV/IFC4_3/HTML/lexical/IfcRelConnectsElements.html) | connection geometry is optional; without it the receiver must work it out (R) |
| Analytical model, if present | [`IfcStructuralAnalysisModel`](https://standards.buildingsmart.org/IFC/DEV/IFC4_3/HTML/lexical/IfcStructuralAnalysisModel.html), curve members, point connections, load groups | all items must share one placement (R) |
| End releases | [`IfcRelConnectsStructuralMember`](https://standards.buildingsmart.org/IFC/DEV/IFC4_3/HTML/lexical/IfcRelConnectsStructuralMember.html).AppliedCondition | belongs to the analytical side; the condition is optional (R) |

Schema difference to plan for: material profile sets arrived with IFC4, so in IFC2x3 the section normally comes from the swept solid (G).

### 3.2 How real files go wrong

| Problem | Evidence | Suggested handling |
|---|---|---|
| Member ends do not meet | An Idaho National Laboratory tool needed an explicit snapping step: girders to columns, then joists to girders, then diagonals to columns ([slides](https://inldigitallibrary.inl.gov/sites/sti/sti/Sort_94066.pdf)) (R) | tolerance-based matching by member role; report every move and its distance |
| Members silently missing after transfer | A [2026 workshop paper](https://ceur-ws.org/Vol-4352/paper12.pdf): columns vanished when a slab was present, with 25 warnings that did not name the cause (R) | count members in and out; fail loudly |
| Materials or loads lost | [Import and export experiments](https://par.nsf.gov/servlets/purl/10058656) with common packages (R) | never assume a grade silently; list defaults used |
| Material is just a generic word | [Inspection of 57 practice models](https://pure.tudelft.nl/ws/files/88168353/applsci_11_02232.pdf): inaccurate in 11, absent in 2 (R) | mapping table supplied by the user |
| Wrong or generic entity class | same study: proxies misused, a slab stored as a wall (R) | classify by geometry as well as by class |
| Wrong site coordinates | same study: completely wrong in 24 of 57 (R) | analyse in local coordinates; ignore the site origin |
| Names in national languages | same study (R) | do not parse section names as the only source |
| Brep only, no profile | permitted by the schema (R, 3.1) | fit a section from the mesh, or list as unresolved |
| Axis at top of steel, or offset | cardinal points and axis offsets (R, 3.1) | rigid offsets, or a documented simplification |

The [buildingSMART validation service](https://buildingsmart.github.io/validate/user/index.html) describes syntax, schema and rule checks. Its guide does not mention whether members meet (R). A valid file can still be useless for analysis.

---

## 4. IFC library or own parser

| Option | Licence | State | For | Against |
|---|---|---|---|---|
| [xBIM Essentials](https://github.com/xBimTeam/XbimEssentials) | [CDDL](https://raw.githubusercontent.com/xBimTeam/XbimEssentials/master/LICENCE.md) (R) | [6.1.605, 15 July 2026](https://www.nuget.org/packages/Xbim.Essentials); .NET Standard 2.0/2.1, .NET 8, .NET 10 (R) | complete schemas (2x3, 4, 4x3 packages), mature | seven packages; file-level copyleft; its README calls the separate geometry package Windows-only (R) |
| [GeometryGymIFC](https://github.com/GeometryGym/GeometryGymIFC) | [MIT](https://raw.githubusercontent.com/GeometryGym/GeometryGymIFC/master/LICENSE) (R) | [26.11.30, 30 November 2026](https://www.nuget.org/packages/GeometryGymIFC_Core); .NET Standard 2.0 to .NET 10 (R) | permissive, one package, active | [commits](https://api.github.com/repos/GeometryGym/GeometryGymIFC/commits?per_page=3) sampled come from one author (R) |
| Own STEP reader | ours | to write | small, no dependency, can report bad lines precisely, suits the from-scratch aim | string encodings, complex instances, schema differences between versions |

**Recommendation: write a small reader, and use GeometryGymIFC only in the test project as an independent cross-check** (counts of members, placements and profile dimensions must agree). Reasons:
- A frame needs a few dozen entity types, not the whole schema.
- The STEP physical file format is a plain list of `#id=TYPE(args);` records (G).
- The hard part of the project is interpreting geometry, which neither library does.

Read tolerantly: keep unknown entities as raw records, and stream, since the clinic model is 19 MB. If the reader takes longer than about a week of effort, switch to GeometryGymIFC as a runtime dependency; MIT allows it.

---

## 5. Sparse direct solver

### 5.1 Problem shape

Six freedoms per node, so 1,000 to 20,000 nodes give 6,000 to 120,000 equations. The matrix is symmetric, with dense 6 by 6 blocks. It is positive definite for a stable structure, and indefinite for a shifted matrix `K - sigma M` or beyond the buckling load.

### 5.2 What to write by hand

| Step | Choice | Reference |
|---|---|---|
| 1. Graph | order nodes, not equations: the graph is six times smaller and blocks stay together | own reasoning |
| 2. Ordering | approximate minimum degree on the node graph | [AMD user guide](https://svn.r-project.org/R-packages/branches/Matrix-mer2/inst/doc/UFsparse/AMD_UserGuide.pdf) (S); Amestoy, Davis and Duff, doi 10.1145/1024074.1024081 |
| 3. Symbolic | elimination tree, column counts | [Davis, Rajamanickam and Sid-Lakhdar survey](https://people.engr.tamu.edu/davis/publications_files/survey_tech_report.pdf), section 4 (R) |
| 4. Numeric, first version | up-looking LDL^T | [LDL user guide](https://svn.r-project.org/R-packages/branches/Matrix-mer2/inst/doc/UFsparse/ldl_userguide.pdf): under 50 lines of code (S) |
| 5. Numeric, fast version | left-looking supernodal, with relaxed supernodes | survey, section 9.1 (R) |
| 6. Nested dissection | geometric: storeys are natural separators in a building | survey, section 8.6 (R); the storey idea is ours |

Facts that guide the design (all R, from the survey):
- CHOLMOD uses the simple up-looking method when flops divided by nonzeros in L is below 40, and the supernodal method above that. Compute this ratio, and let it choose.
- Minimum degree works well on many matrices. Nested dissection is often better on 2-D and 3-D discretisations.
- Planar-type graphs of size n have fill of order `n log n` and work of order `n^1.5` under nested dissection.

Practical points (D):
- LDL^T gives the inertia. By Sylvester's law, the number of negative pivots of `K - sigma M` is the number of eigenvalues below sigma. Use it to prove that no mode was missed (see V11).
- Factor once per stiffness, then solve all load cases together.
- Unpivoted LDL^T is safe for positive definite matrices. Near a shift that equals an eigenvalue it can break down: move the shift and try again.
- A near-zero pivot identifies a mechanism. Report the node and direction.

**Not worth writing:** general multilevel graph partitioning (as in METIS), distributed solvers, full pivoting.

### 5.3 Licences, if any code is consulted

| Code | Licence |
|---|---|
| AMD | BSD 3-clause |
| LDL, CSparse, most of CHOLMOD | LGPL 2.1 or later |
| CHOLMOD Supernodal | GPL 2 or later |
| [QDLDL](https://github.com/osqp/qdldl) | Apache 2.0; quasidefinite input, no ordering mentioned |
| [METIS](https://raw.githubusercontent.com/KarypisLab/METIS/master/LICENSE) | Apache 2.0 |
| [CSparse.NET](https://www.nuget.org/packages/CSparse) 4.4.1 (24 August 2026) | LGPL 2.1 |

First three rows from the [SuiteSparse licence file](https://raw.githubusercontent.com/DrTimothyAldenDavis/SuiteSparse/dev/LICENSE.txt); all R. Work from the papers, not from LGPL or GPL sources. CSparse.NET is a good benchmark opponent, in a separate benchmark project.

---

## 6. Existing tools and the gap

### 6.1 What is already well served

| Tool | Covers | Limits | Licence |
|---|---|---|---|
| [Pynite](https://github.com/JWock82/Pynite) 3.3.1 | 3-D frames, P-Delta, modal, steel pushover, plates, load combinations, PDF reports, tested against textbooks | no IFC or code checks mentioned; Python | [MIT](https://raw.githubusercontent.com/JWock82/Pynite/main/LICENSE) (R) |
| [Frame3DD](https://hpgavin.github.io/frame3dd/) | 3-D frames, geometric stiffness, modal, condensation | text input, no design checks mentioned | GPL-3.0 or later (R) |
| [OpenSees](https://opensees.berkeley.edu/OpenSees/copyright.php) | nonlinear and seismic research | commercial products need permission | own licence (R) |
| CalculiX | general solid finite elements | beams are expanded into solids, impractical for large frames according to a [third party](https://github.com/tenko/feapy) (R) | GPL (S) |
| [BriefFiniteElement.NET](https://github.com/BriefFiniteElementNet/BriefFiniteElement.Net) | the main open C# option found; linear statics | dynamics incomplete; buckling and P-Delta not mentioned; [last NuGet release August 2023](https://www.nuget.org/packages/BriefFiniteElement.NET) | LGPL-3.0 (R) |
| [adapy](https://github.com/Krande/adapy) | reads and writes IFC, converts between solvers | calls itself experimental; no code checks mentioned | GPL-3.0 (R) |
| [ifc2ca](https://github.com/IfcOpenShell/IfcOpenShell/tree/v0.8.0/src/ifc2ca) | IFC to Code_Aster | needs Salome-Meca; whether it accepts plain physical models is ? | LGPL-3.0 or later (S) |

Candidly: **another frame solver is not a contribution.** Pynite and OpenSees already do that well, and commercial packages do IFC import and AISC checks.

### 6.2 What appears to be missing

| Gap | Evidence |
|---|---|
| Open conversion of a physical IFC frame into a connected analytical model | The nearest work, at Idaho National Laboratory, handles steel frames and planned to open-source later ([record, March 2024](https://www.osti.gov/biblio/2491410)) (R). No public release was found. A [2024 paper](https://mdpi.com/2075-5309/14/8/2475) filters structural entities into a new file and reports no quantitative accuracy (R) |
| A measured error rate for that conversion on public models | none found in any source above |
| One traceable chain from IFC entity to node, to force, to clause, to report line | no open tool found |
| An actively developed .NET frame library with second-order, modal and buckling analysis | see BriefFiniteElement.NET above |

"Not found" reflects a limited search, not proof of absence.

**Most valuable target:** the connectivity step, treated as a measurable problem. For every member end, state what it was joined to, the distance moved, the rule that applied, and what stayed unresolved. Then publish precision and recall against hand-labelled public models. The solver and checks make the result useful, but this is the part others lack.

---

## 7. AISC 360 checks

### 7.1 What can be implemented

The current edition is 360-22 (S). The examples below are for 360-16. Choose one edition, name it in every report, and check the differences; they were not reviewed here.

| Check | Chapter | Test data available |
|---|---|---|
| Direct analysis: 0.8 stiffness factor, 0.2 % notional loads | C | summary in an [AISC Engineering Journal article](https://ej.aisc.org/index.php/engj/article/download/1209/1208/1208) (R) |
| Tension yielding and rupture | D | values inside the STAAD pages below |
| Flexural buckling | E3 | yes |
| Torsional and flexural-torsional buckling | E4 | yes |
| Bending, compact I: yielding, lateral-torsional buckling | F2 | yes |
| Bending, noncompact flange; minor axis | F3, F6 | yes |
| Shear | G | values inside the STAAD pages below |
| Axial force with bending | H1 | yes |
| Approximate amplification, B1 and B2 | Appendix 8 | V6 as a cross-check |

Leave out at first: slender elements (E7), composite members, connections, plate girders.

### 7.2 Numeric examples

All pages R, E = 29,000 ksi. "Recomputed" is D, from the chapter equations. Section properties marked G below come from general knowledge of the section tables, and reproduce the published intermediate values.

| Example | Input | Published | Recomputed |
|---|---|---|---|
| [Compression, W14x90](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v20/en/GUID-5B3454F6-B126-E354-4934-09173F13E4C5.html) | Fy 50, Lx 30 ft, Ly 15 ft, A 26.5, KL/r 58.63 and 48.70 | design strength 927.5 kip (x), 1003 kip (y); E4 with Lz 30 ft gives 837.0 kip and governs (STAAD only; J 4.06, Cw 15,930, Ix 999, Iy 362) | 927.5, 1002.6; E4 837.7 with G = 11,200 ksi |
| [Compression, W14x120](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v19/en/GUID-5889D086-5567-D4E9-9147-09173F13E4C5.html) | Fy 65, L 30 ft, A 35.3, KL/r 96.14 | 865 kip (AISC example), 857.8 kip (STAAD) | 857.8 |
| [Bending, W18x50 braced](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v20/en/GUID-5889D07D-5567-D4E9-9147-09173F13E4C5.html) | Fy 50, Zx 101 | 378.8 kip·ft (LRFD), 252.0 (ASD) | same |
| [Bending, W18x50, Lb 11.7 ft](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v15/en/GUID-5889D07F-5567-D4E9-9147-09173F13E4C5.html) | Cb 1.01, Sx 88.9; rts 1.98; ry 1.65, J 1.24, ho 17.4 (G) | Lp 69.9 in, Lr 203 in, Mn 338.5 kip·ft | 69.94, 203.3, 338.9 |
| [Interaction, W14x99, 14 ft](https://docs.bentley.com/LiveContent/web/STAAD.Pro%20Help-v21/en/GUID-AC54D87C-C436-406B-9FFB-360DD861343C.html) | Fy 50, K = 1, flange slenderness 9.34 (limits 9.15 and 24.1); A 29.1, ry 3.71, Zx 173, Sx 157, Zy 83.6, Sy 55.2, rts 4.14, J 5.37, ho 13.4 (G); LRFD Pr 400 kip, Mx 250, My 80 kip·ft | Pc 1130, Mcx 642, Mcy 311, ratio 0.929 | 1127, 642.2 (Cb = 1), 311.4; 0.929 from the published capacities |
| same, ASD | 267 kip, 167, 53.3 kip·ft | Pc 751, Mcx 428, Mcy 207, ratio 0.931 | 0.931 from the published capacities |

Suggested tolerance: 1 %. The AISC examples round intermediate values and use tables. The W14x90 page contains two arithmetic typos (947.462 kip, and "180 kips" dead load); the values above are the consistent ones. It is also a good lesson: its hand check omits E4, which governs.

### 7.3 Copyright limits

This is not legal advice.

| Point | Source |
|---|---|
| US copyright does not extend to a procedure, system or method of operation | [17 U.S.C. 102(b)](https://www.copyright.gov/title17/92chap1.html) (R) |
| AISC 360 forbids reproducing any part without written permission | front matter of the 2016 edition, [university copy](https://user.eng.umd.edu/~ccfu/ref/a360-16-spec-and-commentary.pdf) (R) |
| AISC's standing permission letter covers copies of the complete document only, not databases or online posting | [letter](https://www.aisc.org/globalassets/aisc/publications/standards/permission-letter-for-specs-codes-and-standards.pdf) (S; the page refuses automated access) |
| A US appeals court found non-commercial posting of standards incorporated into law to be fair use | [case summary](https://www.copyright.gov/fair-use/summaries/amsoc-publicresourceorg-dccirc2023.pdf) (S). A narrow ruling; do not lean on it |
| The shapes database is a free download, but older versions had separate commercial and end-user licences | [AISC page](https://www.aisc.org/publications/steel-construction-manual-resources/16th-ed-steel-construction-manual/aisc-shapes-database-v16.0/), [v13.2 readme](https://www.scribd.com/doc/240372456/AISC-Shapes-Database-Readme-13-2) (S). Terms of the current version: ? |

Working rules for this repository:
1. Implement the equations in our own code, and cite clause and equation numbers.
2. Write explanations in our own words. No copied clauses, commentary, figures or whole tables.
3. Do not commit the shapes database. Compute properties from the profile dimensions in the IFC file, or read a copy the user supplies. Include fillets where the file gives a radius, since omitting them lowers the area.
4. Type in only the few section properties that a test needs, with the source.
5. Do not commit or rehost the specification.

### 7.4 Strength of American grades

Smallest yield and tensile strength in MPa, as `Materials.cs` has them. The standards themselves were not opened.

| Standard | Grade: yield / tensile | Source |
|---|---|---|
| A572 | 42: 290 / 415, 50: 345 / 450, 55: 380 / 485, 60: 415 / 520, 65: 450 / 550 | [SSAB](https://www.ssab.com/en-us/brands-and-products/commercial-steel/structural-steel/astm-a572) and others (S) |
| A913 | 50: 345 / 450, 60: 415 / 520, 65: 450 / 550, 70: 485 / 620 | [ArcelorMittal](https://ami.arcelormittal.com/structural-shapes/A913_HighStrengthSteel/) and others (S) |
| A500, round tubes | A: 230 / 310, B: 290 / 400, C: 315 / 425, D: 250 / 400 | [Wikipedia](https://en.wikipedia.org/wiki/ASTM_A500) (R); B also in the commentary to AISC 360-16 (R) |
| A500, square and rectangular tubes | A: 270 / 310, B: 315 / 400, C: 345 / 425, D: 250 / 400 | the same |
| A53 | A: 205 / 330, B: 240 / 415 | [Federal Steel Supply](https://www.fedsteel.com/products/carbon-pipe-and-tube/astm-a53/) (S). Butt-welded pipe (type F) of grade A is weaker |

The 2021 edition of A500 raised some strengths ([Steel Tube Institute](https://steeltubeinstitute.org/wp-content/uploads/2022/08/HSS_Article_ASTM-080722.pdf), R). Files do not
name the edition, so the older and lower values are used, which are also those of the edition that AISC 360-16 refers to.

---

## 8. Open items

- Open the 22-frame dataset (V12), and confirm geometry and result columns.
- Find a 3-D frame buckling problem with published numbers. Teh (2004), "Beam element verification for 3D elastic steel frame analysis", is the likely source; the [repository copy](https://ro.uow.edu.au/engpapers/637) refused access.
- Confirm dimensions of FV2 on a page that states them in full.
- Ask for a licence on IfcOpenShell/analysis-models.
- Read the licence shipped with the current AISC shapes database.
- Review changes between AISC 360-16 and 360-22.
