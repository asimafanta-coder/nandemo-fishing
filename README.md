# なんでも釣りゲーム

湖・海・渓流・氷の湖・アマゾン・港で、魚からクジラ、伝説レアまで「なんでも」釣れる一人称の釣りゲーム。
釣った魚で戦う「魚バトル」、拾った材料で竿を作る「クラフト」、釣り大会、称号もある。

## 遊ぶ

**ブラウザで遊ぶ（GitHub Pages）**：このリポジトリの Pages のURLを開くだけ。パソコンでもスマホでも遊べる。

- 操作（パソコン）：WASD で移動、マウスで見回す、左クリック長押し→離すで投げる、アタリで左クリック、長押しで巻く、Q / E でドラグ、M でメニュー
- 操作（スマホ）：左のスティックで移動、右の大きいボタンで投げる・巻く
- セーブは、遊んでいる端末（ブラウザ）に保存される

> GitHub 版は一人用です。オンラインで一緒に遊ぶ・対人戦は、Claude 上の版か Unity 版で使えます。

## フォルダ

| フォルダ・ファイル | 中身 |
|---|---|
| `index.html` | ゲーム本体（1ファイル。three.js を CDN から読みこむ） |
| `unity/` | Unity 版の土台（C# のプログラム、全データ、サーバー側のプログラム）。はじめ方は `unity/README.md` |

## GitHub Pages で公開する

1. このリポジトリの **Settings → Pages** を開く
2. 「Build and deployment」の Source を **Deploy from a branch**、Branch を **main**・フォルダを **/ (root)** にして Save
3. 1〜2分待つと、`https://（ユーザー名）.github.io/（リポジトリ名）/` で遊べる。このURLを友だちに送れば、友だちも遊べる

## Unity 版の秘密の鍵について

`unity/CloudCode/NandemoFishingModule/FishingModule.cs` の `BattleSecret` と `AdminKey` は、仮の文字列（`CHANGE-ME…`）にしてある。
自分のサーバーに送るときだけ自分の鍵に書きかえ、**本物の鍵は GitHub に上げない**こと（上げると誰でもズルができてしまう）。
