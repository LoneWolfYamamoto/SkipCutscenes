# Skip Unskippable Cutscenes (SkipCutscenes) 1.0.0

Lets you skip cutscenes the game does not let you skip, with the game's own skip button. Guided walks and conversations can be fast-forwarded (2x to 5x).

## What it does

- Cutscenes that cannot be skipped in the game can be skipped with the game's own skip button. The cutscene jumps to its last second and then ends as usual.
- Cutscenes the game can already skip are left to the game, including the vote in multiplayer.
- A press that comes too early is remembered. The cutscene is skipped once it has loaded and played for 2 seconds (8 seconds in the two Fatalis quests and in the first Odogaron cutscene).
- When a scene is skipped, its voices and sounds are faded out too, so they do not go on after it.
- The staff rolls of the endings can be skipped too.
- In the parts where you walk along with a guide, and in conversations, you can fast-forward: one press of a button switches it on, the next switches it off. The whole game runs faster and the lines go on by themselves. Questions are never answered for you.
- You can run where the game makes you walk.

## Requirements

- Monster Hunter: World: Iceborne (PC / Steam), game version 15.23 (build 421810).
- SharpPluginLoader 2.0.0 (https://github.com/Fexty12573/SharpPluginLoader) and the .NET 8 runtime. With another version of SharpPluginLoader some features may switch themselves off.

## Installation

1. Install SharpPluginLoader 2.0.0 first.
2. Extract the zip into the game folder (the folder that contains `MonsterHunterWorld.exe`), so that `nativePC\plugins\CSharp\SkipCutscenes\SkipCutscenes.dll` exists.
3. The config file `nativePC\plugins\CSharp\SkipCutscenes\SkipCutscenes.json` is created on the first start. Edit it while the game is closed.

## Usage

- During a cutscene, press the game's own skip button: `X` on the keyboard by default, Options / Menu / START on a controller. A small line on the screen shows the button for the first 6 seconds.
- In a guided walk or a conversation, press `Left Shift`, or `R1` (RB) on a controller, briefly to switch the fast forward on, and again to switch it off. In a conversation, press it after the text has appeared. It stays on for the next walks and conversations until you press again in one of them, or close the game. The game runs at normal speed everywhere else, and while a monster is after you.
- `F5`: opens the settings menu. Most settings below can be changed there while you play.

## Settings

| Setting | Default | Description |
|---|---|---|
| `Name` | `"SkipCutscenes"` | Config name used by SharpPluginLoader. Do not change. |
| `Version` | `"1"` | Config format field of SharpPluginLoader, not the mod version. Leave it as it is. |
| `Enabled` | `true` | Switches the mod on or off. |
| `AutoSkip` | `false` | `true`: skips every cutscene the mod may skip by itself, without a press. |
| `MinFrames` | `120` | A cutscene must have played this many frames before it is skipped (60 = 1 second), 120 to 1200. |
| `FatalisMinFrames` | `480` | The same for the quests The Black Dragon and Dawn's Triumph, 120 to 1200. |
| `BlockedDemoIds` | `[]` | Numbers of cutscenes that are never skipped. |
| `BlockedQuestIds` | `[]` | Numbers of quests whose cutscenes are never skipped. |
| `FastForward` | `true` | Fast forward in guided walks and conversations, switched on and off with a button. |
| `FastForwardSpeed` | `3` | Its speed, from 2 to 5. One frame never moves the game by more than 3/60 of a second, so at a low frame rate it is less. |
| `FastForwardKeys` | `["LeftShift"]` | Keys for the fast forward, with the names of SharpPluginLoader (`LeftShift`, `LeftControl`, `Tab`, `F`, ...). Not in the menu: edit it in the json while the game is closed. |
| `FastForwardButtons` | `["R1"]` | Controller buttons for the fast forward: `R1`, `R2`, `L1`, `L2`, `R3`, `L3`, `Up`, `Down`, `Left`, `Right`, ... Not in the menu either. |
| `RunInWalks` | `true` | Lets you run where the game makes you walk. While the game moves your hunter by itself, you still walk. |
| `ShowHint` | `true` | Shows the skip button on the screen for the first 6 seconds of a cutscene that can be skipped. When you press the button in one that is never skipped, it shows why. |
| `Language` | `"en"` | Language of the settings screen, `"en"` or `"ja"`. Follows the language of the F5 menu. The short texts over the game are always in English. |
| `WriteLog` | `false` | `true` writes a log to `nativePC\plugins\CSharp\SkipCutscenes\logs\`. `false`: no log file or folder is created. |

## Settings menu (F5)

- Press `F5` in the game to open the settings menu. It is built into this mod, so there is nothing else to download.
- The menu lists all SharpPluginLoader mods you have installed. Most mods by LoneWolfYamamoto can be switched on and off and set up there while you play.
- With several of these mods installed, there is still only one menu.
- The menu starts in English and can be switched to Japanese. The language also applies to the settings screens of the mods. Its key (`MenuKey`), its language and the values you change are kept in `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json`. Mods with a settings screen of their own keep their settings in their own json file.
- A value you changed in the menu is used again at the next start, even if you edit the mod's config file. To change it, use the menu again, or delete `ModMenuSettings.json` while the game is closed.

## Multiplayer

- There is no fast forward while other hunters are in your quest, because it would also change the speed of the monsters for them.
- It works the same in multiplayer. Each hunter sees their own cutscene, so yours is skipped and the others keep watching theirs. Only the players who want to skip need this mod.

## Known issues

- The guide keeps walking at their own pace, so you may have to wait for them when you run ahead.
- The quest timer also runs faster during fast forward.
- If a scene causes trouble when skipped, add its number (shown in the menu under Advanced as the last cutscene) to the list of cutscenes never skipped.

## Compatibility

- Do not use it together with another mod that skips cutscenes.

## Uninstallation

Close the game and delete the folder `nativePC\plugins\CSharp\SkipCutscenes`. When you have removed all mods by LoneWolfYamamoto, you can delete the folder `ModMenuSettings` too.

## Disclaimer

- This is an unofficial mod. It is not affiliated with Capcom or Nexus Mods. Monster Hunter is a trademark of Capcom Co., Ltd.
- The mod reads and writes values in the game's memory while the game runs. Back up your save data and use it at your own risk.
- The software is provided "as is", without warranty of any kind (see `LICENSE`). The author is not responsible for any damage resulting from its use.

## Credits

- SharpPluginLoader by Fexty (MIT License): https://github.com/Fexty12573/SharpPluginLoader

## Building from source

1. Install the .NET 8 SDK.
2. Copy `SharpPluginLoader.Core.dll` from `<game>\nativePC\plugins\CSharp\Loader\` into a folder named `ref` next to `SkipCutscenes.csproj` (or pass the folder with `-p:SplRefDir=<folder>/`).
3. Run `dotnet build -c Release`. The plugin is written to `bin\Release\net8.0\SkipCutscenes.dll`.

## License

MIT License, Copyright (c) 2026 LoneWolfYamamoto. See `LICENSE` (`LICENSE.txt` in the zip).

Source: https://github.com/LoneWolfYamamoto/SkipCutscenes

## 日本語

**飛ばせないムービーを飛ばす**

ゲームでは飛ばせないムービーを、いつものスキップボタンで飛ばせるようにします。案内役と歩く場面と会話は早送りできます（2〜5 倍）。

### 概要

- ゲームでは飛ばせないムービーを、ゲームのスキップボタンで飛ばせます。最後の 1 秒まで早送りし、そのあとはいつもどおり終わります。
- もともと飛ばせるムービーには手を出しません。マルチプレイの投票もゲームのままです。
- 早すぎるボタンは覚えておき、ムービーの読み込みが済んで 2 秒たってから飛ばします（ミラボレアスの 2 つのクエストと、オドガロンが初めて出るムービーは 8 秒）。
- 飛ばすときは、ムービーの声や効果音も小さくして止めるので、あとに残りません。
- エンディングのスタッフロールも飛ばせます。
- 案内役と歩く場面と会話では、早送りができます。ボタンを押すたびにオン・オフが切り替わります。オンの間はゲーム全体が速く進み、セリフも自動で進みます。質問に勝手に答えることはありません。
- 歩くことしかできない場面でも走れます。

### 使い方

- ムービー中に、ゲームのスキップボタンを押します（キーボードの初期設定は `X`、コントローラーは Options / Menu / START）。ムービーの初めの約 6 秒間、画面に小さくボタンが出ます。
- 案内役と歩く場面と会話では、左 `Shift`（コントローラーは `R1`）を短く押すと早送りがオンになり、もう一度押すとオフになります。会話では、文字が出てから押してください。そういう場面でもう一度押すか、ゲームを閉じるまで、オンのままです。それ以外の場面と、モンスターに狙われている間は、ふつうの速さです。
- `F5`：設定メニューを開きます。下の設定のほとんどを、ゲーム中に変えられます。

### 主な設定

- `AutoSkip`（初期値 `false`）：`true` にすると、この MOD が飛ばせるムービーを、ボタンなしで自動で飛ばします。
- `ShowHint`（初期値 `true`）：スキップボタンを画面に出します。飛ばせない場面でボタンを押したときは、その理由を出します。
- `FastForwardSpeed`（初期値 `3`）：早送りの速さ。2〜5 倍で決めます。フレームレートが低いと遅くなります（60 fps で 3 倍、30 fps で 1.5 倍まで）。
- `FastForwardKeys`（初期値 `LeftShift`）、`FastForwardButtons`（初期値 `R1`）：早送りのキーとボタンです。
- `RunInWalks`（初期値 `true`）：歩くことしかできない場面で走れるようにします。
- `BlockedDemoIds`、`BlockedQuestIds`（初期値はどちらも空）：飛ばさないムービーとクエストの番号です。

全設定は上の英語の Settings の表にあります。

### マルチプレイ

- 早送りは、ほかのハンターがいるクエストでは働きません。ほかの人のモンスターの動きまで変わってしまうためです。
- マルチプレイでも同じように動きます。ムービーはハンターごとに流れるので、自分の分だけが飛び、ほかの人はそのまま見られます。入れるのは、飛ばしたい人だけで足ります。

### 注意点

- 走って先に行っても、案内役は自分の速さで歩くので、待つことがあります。
- 早送りの間は、クエストの残り時間も速く減ります。
- 飛ばすと問題が出るムービーは、メニューの くわしい設定（Advanced）に、最後の場面として出る番号を、飛ばさないムービーの一覧に足してください。

### 他の MOD との併用

- ムービーを飛ばすほかの MOD とは一緒に使わないでください。

### クレジット

- SharpPluginLoader（Fexty、MIT License）：https://github.com/Fexty12573/SharpPluginLoader

### 必要なもの

- Monster Hunter: World: Iceborne（PC / Steam）ver. 15.23（build 421810）
- SharpPluginLoader 2.0.0（https://github.com/Fexty12573/SharpPluginLoader）と .NET 8 ランタイム。ほかの版では一部の機能が止まることがあります。

### 導入

- SharpPluginLoader 2.0.0 を先に導入します。
- zip をゲームフォルダ（`MonsterHunterWorld.exe` のある場所）に展開し、`nativePC\plugins\CSharp\SkipCutscenes\SkipCutscenes.dll` の位置に置かれるようにします。
- 設定ファイル `nativePC\plugins\CSharp\SkipCutscenes\SkipCutscenes.json` は初回起動時に作られます。編集はゲームを閉じてから行ってください。

### 設定メニュー（F5）

- ゲーム中に `F5` を押すと、設定メニューが開きます。この MOD に入っているので、ほかに導入するものはありません。
- メニューには、導入している SharpPluginLoader の MOD がすべて並びます。LoneWolfYamamoto の MOD は、ほとんどがゲーム中にオン/オフと設定を変えられます。
- この作者の MOD を複数入れていても、メニューは 1 つだけです。
- 初めは英語で、画面の上で日本語に切り替えられます。各 MOD の設定画面も同じ言語になります。メニューのキー（`MenuKey`）、言語、変えた値は `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json` に残ります。自分の設定画面を持つ MOD の設定は、その MOD の json に残ります。
- メニューで変えた値は、MOD の設定ファイルを書き換えても、次の起動でまた使われます。変えるときはメニューで変え直すか、ゲームを閉じて `ModMenuSettings.json` を削除してください。

### 削除

- ゲームを閉じて `nativePC\plugins\CSharp\SkipCutscenes` フォルダを削除します。
- この作者の MOD をすべて削除したら、`ModMenuSettings` フォルダも削除できます。

### 注意

- 非公式の MOD です。Capcom および Nexus Mods とは関係ありません。Monster Hunter は株式会社カプコンの商標です。
- ゲームの実行中にメモリ上の値を読み書きします。セーブデータのバックアップを取り、自己責任でお使いください。
- 無保証です。使用によって生じた損害について、作者は責任を負いません。

### ライセンス

- MIT License（Copyright (c) 2026 LoneWolfYamamoto）。ソース：https://github.com/LoneWolfYamamoto/SkipCutscenes
