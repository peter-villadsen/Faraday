# relate_ffi for Android

`librelate_ffi.so` built from [relatedb/relate](https://github.com/relatedb/relate) at commit
`2e1b4ad81adb06a7d248f861cfc788a4fb9dfc68` (`chore(release): v1.5.0`), the commit the
Relate.Net 1.5.0 NuGet package was packed from, so the C ABI matches the managed wrapper.

| ABI | Rust target | Linked against | LOAD alignment |
|---|---|---|---|
| `arm64-v8a` | `aarch64-linux-android` | `libc.so`, `libm.so`, `libdl.so` (bionic) | 16 KB |
| `x86_64` | `x86_64-linux-android` | `libc.so`, `libm.so`, `libdl.so` (bionic) | 16 KB |

Minimum API level 21. Both files are stripped with `llvm-strip --strip-unneeded`.

relate is licensed under the Apache License 2.0; its license text is in [`LICENSE-relate`](LICENSE-relate)
and applies to these two binaries. The rest of this repository is MIT-licensed.

## Rebuilding

Tools: Rust 1.99.1 (pinned by relate's `rust-toolchain.toml`) with the two Android targets,
[`cargo-ndk`](https://github.com/bbqsrc/cargo-ndk) 4.1.2 and Android NDK r28c.

```sh
rustup target add --toolchain 1.99.1 aarch64-linux-android x86_64-linux-android
cargo install cargo-ndk --locked

export ANDROID_NDK_HOME=/path/to/android-ndk-r28c
export RUSTFLAGS="-C link-arg=-Wl,-z,max-page-size=16384"
cd relate
git checkout 2e1b4ad81adb06a7d248f861cfc788a4fb9dfc68
cargo ndk -t arm64-v8a -t x86_64 -P 21 -o target/android-jniLibs build -p relate-ffi --release

NDKBIN=$ANDROID_NDK_HOME/toolchains/llvm/prebuilt/windows-x86_64/bin
for abi in arm64-v8a x86_64; do
  $NDKBIN/llvm-strip --strip-unneeded -o <this folder>/$abi/librelate_ffi.so target/android-jniLibs/$abi/librelate_ffi.so
done
```

Each ABI takes about 4–5 minutes on this machine.

**This machine's Visual Studio note:** the MSVC 14.51 toolset only has the `onecore` libraries, so
host build scripts fail with `LNK1104: cannot open file 'msvcrt.lib'`. Either add *"MSVC v14.x –
x64/x86 build tools"* in the Visual Studio Installer, or set
`LIB=<VC>\lib\onecore\x64;<WindowsKits>\Lib\10.0.26100.0\um\x64;<WindowsKits>\Lib\10.0.26100.0\ucrt\x64`
before building.

When an upgraded Relate.Net package is used, rebuild from the commit that package was packed from
(see `repository/@commit` in its `.nuspec`).
