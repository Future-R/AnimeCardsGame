# AGENTS.md —— 给执行本项目的 AI / 开发者

本项目：综漫同人卡牌游戏（炉石式玩法 + 5 随从槽 + 5 法术槽），Godot 4.6 .NET (C#)，目标平台 Windows + Android。
单人肉鸽闯关；1v1 / 2v2 联机对战；**不自建服务器**（Photon 托管中继 + 局域网直连）。

## 必读顺序
1. `docs/01_游戏规则.md` —— 规则与关键词定义（规则以此为准）
2. `docs/02_技术架构.md` —— 工程结构、引擎设计、确定性约束
3. `docs/03_卡牌数据规范.md` —— 卡牌 JSON Schema + 效果 DSL
4. `docs/04_联机方案.md` —— 帧同步(锁步)协议与传输层
5. `docs/05_肉鸽模式.md`
6. `docs/06_开发路线图.md` —— **按里程碑顺序执行，每步都有验收标准**
7. `docs/07_待确认问题.md` —— 遇到这里列出的问题，按"默认方案"实现并保持可配置
8. `docs/08_美术与UI规范.md` —— **3D 模玩亚克力风格 + 极简 UI**，所有表现层工作必须遵守

## 硬性约定
- `src/CardGame.Core` 是纯 C# 类库，**禁止引用 Godot**。所有规则逻辑只能写在这里；Godot 层只做表现与输入。
- Core 必须**确定性**：禁止 `System.Random`、`float/double` 参与规则、`DateTime`、遍历 `HashSet/Dictionary` 决定顺序、`GetHashCode()` 做状态哈希。随机数只能用 `GameState.Rng`。
- UI 永远不直接修改 `GameState`，只能提交 `GameCommand`，并消费引擎产出的 `GameEvent` 播放动画。
- 每实现一张卡或一个关键词，必须在 `tests/CardGame.Core.Tests` 中加单元测试。
- 卡牌数据只来自 `godot/data/cards/*.json`；卡图在 `godot/assets/cards/{id}.webp`。
- 美术：战斗为 3D 桌面（Forward+ / 安卓 Mobile 渲染器），模型程序化生成；UI 只保留必要信息，卡面不放长文本，不加引导文字。
- 卡牌基础数据来自设计稿 md，经 `tools/CardImporter` 生成 `setN.json`（**不要手改**）；效果写在 `setN.effects.json`。
- 代码注释与提交信息可用中文；标识符用英文。
- 构建命令：`dotnet build AnimeCardsGame.sln`；测试：`dotnet test`。
