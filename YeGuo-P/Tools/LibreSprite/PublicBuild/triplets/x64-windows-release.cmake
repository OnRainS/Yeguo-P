set(VCPKG_TARGET_ARCHITECTURE x64)
set(VCPKG_CRT_LINKAGE dynamic)
set(VCPKG_LIBRARY_LINKAGE dynamic)
set(VCPKG_BUILD_TYPE release)
# Keep machine-specific vcpkg build paths out of PE debug-directory records.
set(VCPKG_LINKER_FLAGS_RELEASE "/PDBALTPATH:%_PDB%")
