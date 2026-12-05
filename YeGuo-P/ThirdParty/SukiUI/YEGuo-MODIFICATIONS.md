# SukiUI source fork (MIT)

Upstream: https://github.com/kikipoulet/SukiUI/tree/495a238268b8778ecd71b20f6727e82a17df38da
Downloaded archive SHA-256: fd257c0e88f3a84da6974539847e9cdba015f9443e10925da5d7f35cbe3af3d7

Only the SukiUI library is included, not its demo or documentation assets. The unused ConditionalXAML extensions and their Apache-2.0 dependency were removed. Unused Roboto resources and the unverified Icons8 image were removed; the file chooser uses an original generic vector icon. Quicksand fonts remain unchanged under OFL 1.1. Project settings target .NET 10 and the application's existing Avalonia versions. All upstream MIT notices are retained.

Font copyright from the bundled font metadata: Copyright 2019 The Quicksand Project Authors (https://github.com/andrew-paglinawan/QuicksandFamily.git), with Reserved Font Name Quicksand. See QUICKSAND-OFL.txt.

Release builds disable debug symbols to avoid embedding the development checkout path in a PE CodeView record.
