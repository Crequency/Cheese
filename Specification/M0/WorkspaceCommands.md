# Cheese M0 workspace commands

2026-12-17 22:30 · 状态：**首次编译（0 警告 0 错误）、25 个单元测试（全部通过）与首次安装冒烟（v2）已通过**；详见 `records/m0-cheese.md` §12。

本文是 KitX Relaunch M0 所需七个工程命令的 CLI 约定：`init`、`bootstrap`、`restore`、`check`、`build`、`test`、`clean`。它们与 Cheese 既有命令 `setup`、`scripts`、`reference` 并存，互不依赖。实现位于 `Cheese/Workspace/` 与 `Cheese/Options/WorkspaceOptions.cs`，测试位于 `Cheese.UnitTests/Workspace/WorkspaceCommandsTest.cs`。

## 1. 入口与首次安装

- 入口命令名：`cheese`（.NET tool，`ToolCommandName=cheese`）。
- 所有新命令不带必需参数：`cheese <verb>`；可选继承 flag 为 `--verbose`、`--dry-run`、`--fail-fast`（新命令一律遇错即停，`--fail-fast` 只为兼容已有全局选项）。M0 不提供 `--target`、`--root`、`--json`。
- workspace 根 = 从当前目录向上找到的第一个含 `.cheese/` 目录的祖先；因此可在 KitX 根或任意子目录调用。
- 配置固定为 `<root>/.cheese/workspace.json`；`cheese init` 只在文件缺失时写入骨架，不覆盖已有内容。

### 新机器首次获得指定版本 Cheese

已核实：本机全局已装 `cheese 24.10.233.79`，但 `cheese --help` 只列出 `setup`、`scripts`、`reference` 等旧命令，`cheese init --help` 报 `Verb 'init' is not recognized`；nuget.org 上 `cheese` 最新版本就是 24.10.233.79（`api.nuget.org/v3-flatcontainer/cheese/index.json`，10 个历史版本）。因此 **nuget.org 现有制品不含 M0 命令，不能作为 M0 首次安装来源**；目前也没有 GitHub Release 制品或校验和。

选定路径（源码构建原生 .NET tool，不依赖已安装的 Cheese）：

1. 取 Cheese 仓库指定 commit（`https://github.com/Crequency/Cheese.git`，由 Lead 评审提交后写死 commit；当前源码改动未提交，CI 只能先占位）。
2. 准备 .NET SDK 8.0.414+：仓库根 `global.json` 固定 `8.0.414`、`rollForward=latestPatch`。宿主机 SDK 由宿主工具安装（官方 dotnet-install 脚本 / 系统包），不需要 Cheese。
3. 在 Cheese 源码根运行 `pwsh -NoProfile -File scripts/install-cheese.ps1 -Version <version> -ToolPath <dir>`（Windows；Linux/macOS 用 `sh scripts/install-cheese.sh --version <version> --tool-path <dir>`）。脚本执行 `dotnet build Cheese/Cheese.csproj -c Release -p:CheeseVersion=<version> -m:4` → `dotnet pack Cheese/Cheese.csproj -c Release -p:CheeseVersion=<version> -o <temp> --no-build` → `dotnet tool install cheese --tool-path <dir> --version <version> --add-source <temp>`（已装同版本则跳过；已装旧版本走 `tool update`）→ 用 `cheese --version` 验证报告版本包含 `<version>`。**必须显式 build 再 pack**：在 `GeneratePackageOnBuild=true` 下实测 `dotnet pack` 不会重跑 Build，仅 `-p:CheeseVersion` 给 pack 时包版本是新的、程序集 `AssemblyVersion/InformationalVersion` 仍是上一次构建的旧时间版本（首次冒烟即遇到，见记录 §12）。
4. 把 `<dir>` 加入 PATH，或直接用 `<dir>/cheese(.exe)` 调用七个命令。

`-Version` 必须是 3–4 段纯数字版本（如 `0.1.0` 或 `0.1.0.0`；与 `AssemblyVersion` 兼容），否则脚本退出 2。安装脚本自身退出码：0 成功、2 参数/路径/版本错误、3 缺 dotnet 或 SDK 不可用、4 build/pack 或 tool install/update 失败、或安装后 `--version` 与目标版本不符。

`Cheese.csproj` 已改为优先使用 `-p:CheeseVersion=...`（四段数字版本），缺省才沿用旧的按 UTC 时间生成的版本；并关闭 `IncludeSourceRevisionInInformationalVersion`，使指定版本可复现。

实测（2026-12-17）：global.json 选中 SDK 8.0.426；`dotnet build Cheese.sln -c Release -m:4` 成功（0 警告 0 错误，10.42 s）；`dotnet test Cheese.UnitTests/Cheese.UnitTests.csproj -c Release --no-build -m:4` 25/25 通过（4.14 s）；install-cheese.ps1 v2（先 build 再 pack）exit 0（4.75 s），`cheese --version` 输出 `Cheese 0.1.0`，同 ToolPath 复跑 exit 0（0.7 s，缓存短路）。首次 restore 曾联网（NuGet）。仍限制：GitHub Release 制品/校验和不存在；`sh` 安装脚本没有 Linux 实测；脚本内的版本输出校验在 sh 路径未实测。

缓存（供 CI 参考）：`-ToolPath`（`-InstallDir` 为别名）目录可以按 `cheese.lock.json` 哈希缓存，脚本在已装同版本时直接返回 0；NuGet 包缓存默认为 `~/.nuget/packages`。不缓存 `Cheese/obj`、`Cheese/bin`。没有 `CHEESE_HOME` / `CHEESE_CACHE_DIR` 环境变量。

建议 `engineering/ci/cheese.lock.json` 字段：

```json
{
  "repo": "https://github.com/Crequency/Cheese.git",
  "commit": "<40 位 commit>",
  "version": "0.1.0",
  "project": "Cheese/Cheese.csproj",
  "dotnetSdk": "8.0.414",
  "installScript": "scripts/install-cheese.ps1"
}
```

## 2. 命令契约

| 命令 | 读取的配置 | 行为 | 成功 | 失败退出码 |
|---|---|---|---|---|
| `cheese init` | 无（只在缺失时创建骨架） | 在已找到的 workspace 根（否则当前目录）创建 `.cheese/` 与 `.cheese/workspace.json`；已存在则原样保留 | 0 | 2 |
| `cheese bootstrap` | `tools[]` | 逐个运行 `probe`（stdout 须匹配 `expect` 正则且退出 0）；缺失时若有 `install` 则执行并重试；否则打印 `hint`。逐项检查完再汇总 | 0 | 2（配置错/无 tools）、3（任一工具缺失或安装失败） |
| `cheese restore` | `restore[]`、`lockfiles[]` | 先校验并哈希 `lockfiles`（缺失即失败）；顺序执行 `restore` 步骤；结束后比对哈希，变化/消失则打印漂移文件并尝试 `git diff -- <lockfiles>` | 0 | 2、3、4、5 |
| `cheese check` | `tools[]`、`lockfiles[]`、`check[]` | 汇总工具 probe、锁文件存在性、`check` 步骤；三者都未配置视为配置错误 | 0 | 2、3、4、5（先命中的类别） |
| `cheese build` | `build[]`、`artifacts[]` | 顺序执行 `build` 步骤；再验证每个 `artifacts` 路径存在并打印绝对路径（支持文件名级 `*`/`?` 通配） | 0 | 2、3、4、6 |
| `cheese test` | `test[]` | 顺序执行 `test` 步骤，首个非零退出即停 | 0 | 2、3、4 |
| `cheese clean` | `clean[]` | 只删除登记的 workspace 相对路径（文件或目录递归）；拒绝根目录、绝对路径、越界路径、`.git`、`.cheese`；不存在的路径报告 absent 并继续。`clean` 为空是合法的 no-op（返回 0，不删除任何东西） | 0 | 2 |

`--dry-run`：init 不落盘；bootstrap 仍做 probe 但不执行 install（缺失工具仍按 3 报告，只打印将执行的 install）；restore/check/build/test 只打印步骤不执行（build 不验证 artifact）；clean 只打印将删除项。`restore --dry-run` 仍会校验 lockfiles 的存在性（缺失照常返回 5）。

## 3. 退出码

| 码 | 含义 |
|---|---|
| 0 | 成功 |
| 2 | 用法/配置错误：命令行解析失败（非 help/version）、不在 workspace、workspace.json 非法（含 null 元素）、restore/check/build/test 步骤为空、路径越界、`clean` 目标受保护 |
| 3 | 工具链问题：`bootstrap`/`check` 的某工具不可用（或 `install` 失败后仍不可用），或步骤程序无法启动（`process.Start` 失败） |
| 4 | 步骤子进程返回非零（Cheese 打印步骤名、原生命令、退出码后立即停止） |
| 5 | 锁文件问题：声明的锁文件缺失，或 restore 期间内容改变/消失 |
| 6 | `build` 结束后声明的 artifact 缺失 |

`--help` / `--version` 返回 0（CommandLineParser 打印后不算解析失败）。既有旧命令行为未改；既有命令解析失败现在会得到退出码 2（原先是 0）。

## 4. `.cheese/workspace.json`（schemaVersion 1）

读取时大小写不敏感、允许注释与尾逗号；`schemaVersion` 必须为 1。未知字段被忽略。所有路径均相对于 workspace 根。

下面是已确认的 KitX 配置（与 `kitx.workspace.example.json` 相同；字段说明见后）：

```json
{
  "schemaVersion": 1,
  "tools": [
    {
      "name": "rustup",
      "probe": ["rustup", "--version"],
      "expect": "^rustup ",
      "hint": "未找到 rustup。请先安装 rustup（例如 https://rustup.rs），再重试 cheese bootstrap。"
    },
    {
      "name": "rustc 1.99.0",
      "probe": ["rustc", "--version"],
      "expect": "^rustc 1\\.99\\.0 ",
      "install": ["rustup", "toolchain", "install", "1.99.0", "--profile", "minimal", "--component", "rustfmt", "--component", "clippy"],
      "hint": "需要 rust-toolchain.toml 固定的 1.99.0；可运行 rustup toolchain install 1.99.0 --profile minimal --component rustfmt --component clippy 后重试。"
    },
    {
      "name": "cargo 1.99.0",
      "probe": ["cargo", "--version"],
      "expect": "^cargo 1\\.99\\.0 ",
      "hint": "cargo 应使用仓库根 rust-toolchain.toml 的 1.99.0；检查 rustup 与 rust-toolchain.toml。"
    }
  ],
  "restore": [
    { "name": "cargo fetch --locked", "run": ["cargo", "fetch", "--locked"] }
  ],
  "check": [
    { "name": "cargo fmt --all -- --check", "run": ["cargo", "fmt", "--all", "--", "--check"] },
    { "name": "cargo check (workspace, all targets, locked, -j 4)", "run": ["cargo", "check", "--workspace", "--all-targets", "--locked", "-j", "4"] }
  ],
  "build": [
    { "name": "cargo build (workspace, locked, -j 4)", "run": ["cargo", "build", "--workspace", "--locked", "-j", "4"] }
  ],
  "test": [
    { "name": "cargo test (workspace, locked, -j 4, 4 test threads)", "run": ["cargo", "test", "--workspace", "--locked", "-j", "4", "--", "--test-threads=4"] }
  ],
  "lockfiles": ["Cargo.lock", "rust-toolchain.toml"],
  "artifacts": ["target/debug/kitx*"],
  "clean": ["target"]
}
```
```

- `tools[].probe` / `tools[].install`、`*.run` 都是「程序 + 参数」数组；Cheese 用 `ProcessStartInfo.ArgumentList` 直接启动，**不经过 shell**。`cwd` 可省略（默认根），或给 workspace 相对目录。
- `tools[].expect` 是对 probe 的 stdout（跨行匹配）的正则；未给时只看退出码。子进程 stdout/stderr 按 UTF-8 解码与转发；不提供其他编码设置。
- `lockfiles`：restore 前后 SHA-256 必须一致；缺失直接 5。
- `artifacts`：字面路径，或**文件名层**通配（例如 `target/debug/kitx*`）；只匹配所在目录的直接文件。
- `clean`：仅删除登记的路径；Cheese 不会执行 `git clean`，不会碰 `.cheese`、`.git`，也不会删除未登记内容。

### KitX 的正式配置（已落盘，m0-cheese 只读核对）

`KitX/.cheese/workspace.json` 已由 m0-ci-engineering 按 Lead 授权落盘（不在 Cheese 写范围）。本仓库 `Specification/M0/kitx.workspace.example.json` 与该文件内容一致。确认后的内容要点（来自 m0-runtime 答复）：

- tools：`rustup`（probe `rustup --version`，`^rustup `）、`rustc 1.99.0`（`^rustc 1\.99\.0 `；缺失时 `install` = `rustup toolchain install 1.99.0 --profile minimal --component rustfmt --component clippy`）、`cargo 1.99.0`（`^cargo 1\.99\.0 `）。
- restore：`cargo fetch --locked`（不会改锁文件）。
- check：`cargo fmt --all -- --check`；`cargo check --workspace --all-targets --locked -j 4`（M0 先不带 clippy `-D warnings`）。
- build：`cargo build --workspace --locked -j 4`。
- test：`cargo test --workspace --locked -j 4 -- --test-threads=4`。
- lockfiles：`Cargo.lock`、`rust-toolchain.toml`；artifacts：`target/debug/kitx*`（覆盖 `kitx(.exe)`、`kitx-node(.exe)`、`kitx-hello(.exe)` 及附带构建文件）；clean：`target`。
- 只读核对：该 JSON 可解析，键名与结构与 schemaVersion 1 一致；`KitX/rust-toolchain.toml` 为 `channel = "1.99.0"`、profile minimal、components rustfmt/clippy。
- fmt 状态（更正）：m0-runtime 曾提醒 `examples/hello-kitx/**` 未格式化；m0-hello-kitx 于 22:05 在写范围内对 11 个 .rs 做了 `rustfmt --edition 2021`（9 个原有差异，仅格式），并于 22:14:22 重测 `cargo fmt --manifest-path KitX/Cargo.toml --all -- --check` 得到 exit 0、无输出差异。Cheese 未自行复测（未运行 cargo）。Rust 路径不需要 dotnet，桌面 C# 不属于此配置。

## 5. 输出约定

- Cheese 自身进度/摘要 → stdout，前缀 `[cheese]`；错误 → stderr，前缀 `[cheese] error:`。
- 子进程 stdout / stderr 原样分别转发到 Cheese 的 stdout / stderr（echo）。步骤开始时先打印 `[phase i/n] <name>` 与 `$ program args (cwd: ...)`。
- probe 的输出不转发，只在 `[ok]` / `[missing]` 摘要里显示第一行。
- 无 JSON 输出、无日志文件；CI 如需日志由 CI 重定向整个进程输出。

## 6. 未验证 / 限制

- 已实测：`dotnet build Cheese.sln -c Release -m:4`（0 警告 0 错误）、`dotnet test ... --no-build -m:4`（25/25 通过）、install-cheese.ps1 v2（exit 0，`cheese --version` = `Cheese 0.1.0`，同 ToolPath 复跑 0.7 s 短路）、`cheese --help` / `cheese init --help` exit 0 且列出全部七个新命令、`cheese no-such-verb` exit 2、`cheese setup --help` exit 0。
- 仍未实测：真实 KitX 上的 `bootstrap` 只实测了 probe（exit 0），`check/restore/build/test/clean` 只实测了 `--dry-run`（exit 0，均为打印步骤、未调用 cargo）；真实 cargo 编译/测试由 Lead 后续调度。`scripts/install-cheese.sh` 未在 Linux 实测；drift 5 的“步骤改变锁文件”分支没有测试覆盖；旧命令只验证了 help 解析、未跑实际功能。
- 步骤执行是串行的，没有并发、超时、重试配置；M0 够用，后续可加。
- 不处理信号取消；Ctrl+C 由控制台默认终止。
- 没有 `--target` 多目标概念：每个 workspace 一份配置，平台差异用步骤命令/artifact 通配表达。
