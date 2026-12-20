# Cross-platform static OpenUSD SDK

The OpenUSD SDK workflow produces one archive per target for Windows, Linux,
macOS, iOS and Android. Each contains monolithic static OpenUSD, static oneTBB,
headers, CMake exports, schema resources, notices and a build manifest.
The SDK includes Alembic (Ogawa), Draco, Imath and MaterialX. The static
Draco writer header is installed at `pxr/usd/plugin/usdDraco/writer.h`.
MaterialX support covers USD documents and definitions. Imaging, renderers,
HDF5, Python bindings and USD command-line tools remain disabled.

## Build locally

Use a matching host and toolchain from the workflow, Python 3.12, CMake 3.27+
and Ninja. Run these commands from a clean checkout, replacing windows-x64
with a target from extras/sdk/build/specification.json as needed.

```sh
python extras/sdk/build/build.py --target windows-x64 --jobs 2
python extras/sdk/build/sdk.py --target windows-x64
```

The second command packages the SDK in _sdk/windows-x64/sdk-distribution,
verifies the archive after extraction and builds the standalone C++ example
against the relocated SDK. Desktop jobs export and reopen USD, Alembic and
Draco geometry and read a MaterialX standard surface definition. Mobile jobs check
linking and the target binary format. They do not run on a device.

## Use an archive

1. Verify the SHA-256 checksum and extract `openusd-sdk-<target>.tar.gz`.
2. Add both the `usd` and `tbb` directories to `CMAKE_PREFIX_PATH`. See
   extras/sdk/sdk-consumer for linking usd_m with whole-archive retention
   and TBB::tbb.
3. Ship the complete usd/lib/usd directory, including the format plugins and MaterialX libraries. Call `PlugRegistry::GetInstance().RegisterPlugins`
   with its absolute path and a trailing slash, or set `PXR_PLUGINPATH_NAME`
   before USD initializes.
4. Preserve the notices. Android includes runtime/libc++_shared.so from
   the target NDK. Coordinate a single compatible runtime across libraries.
5. Recompile native consumers against the matching headers and libraries.
   OpenUSD uses its standard versioned C++ namespace. Consumers pinned to
   a custom namespace or plugin variable must update their profile checks
   and resource discovery together with the SDK pin.
