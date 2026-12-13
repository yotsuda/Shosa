# Shosa 引き継ぎ (HANDOFF)

動きをテキストで書き、コンパイルして人形の動きにする言語。Lily# の動き版。
リポジトリは `C:\MyProj\Shosa`。このファイルは 2026-11-20 まで根の `CLAUDE.md` だった (ユーザー: ほかのプロジェクトと同じく `docs/HANDOFF.md` に)。
下のパスはリポジトリの根から。
- ★ **2026-12-11：Bamen は Hanamichi (花道) に改名した** (拡張子 `.hana`、拡張 `yotsuda.hanamichi`、診断 `HMxxxx`、フォルダ `C:\MyProj\Hanamichi`)。Shosa と Lily# の中の古い名前 (`tools/icons.js`、コメント、文書) は Hanamichi のセッションが同じ日に直した。古い名前の別名は置かない。
- ★ **2026-12-14: Lily# 0.20.0 が Marketplace に出た。版を 0.4.0 に上げてコミットした (CHANGELOG `## 0.4.0 — 2026-12-14`、VSIX はローカルで作れた)。残りはオーナーの push とタグ `v0.4.0` の push。出す日がずれたら CHANGELOG の日付を直す。**
- **0.4.0 のリリース待ち (2026-12-13)**: 順番はオーナーの了承済みで、Lily# 0.20.0 → すぐ Shosa (と Suonatore) → Cantoria。Lily# 0.20.0 は stems v2 で、Shosa 0.3.0 の Mixer は理由を出して止まり、曲は音符の音で鳴る (文面は「0.17.0 or later」で、新しすぎる Lily# でも古いように読める)。lysc と `lyscPath` は 0.19.0 から変わらない (Lily# に確かめた)。**日は Lily# が知らせてくる** → `package.json` を 0.4.0 に、CHANGELOG の Unreleased を `## 0.4.0 — <日付>` に変えてコミット (push とタグの push はオーナー)。その前にオーナーに見てもらうもの: `life` (153) が一番大事、腕 (145〜148)、154・155、150・151・149、MCP の登録の質問 (144)。VSIX は `tools\pack-extension.ps1` でローカルに作れた。
- ★ **開始時に `C:\MyProj\Hanamichi\docs\repro\REQUESTS.md` の `open` を見る** (2026-11-23〜)。Hanamichi (撮影の言語。`shosa clip` を読んでカメラを解く) からの依頼の 1 枚。使い方は Shosa → Lily# の `docs/repro/REQUESTS.md` と同じ (入れたら `fixed <commit>`、入れないなら `won't`、聞くなら `question`)。2026-11-25: 1 (座る) は `fixed f9ae160`、2 (曲がった道) は `question` (曲線は `@turn` の歩でもう書けた。「この点まで歩く」の語が要るかを Hanamichi に聞いている)。`open` は無い。2026-11-28: 1・2 とも Hanamichi が `done` にした (2 の答え: 行き先を言う語は要らない、行き先は部屋を持つ Hanamichi が数える)。`open` は無い。
- ★ **依頼 3「書いた振りを、手で付けた踊りのように見せる」は `fixed 8d1a18e` にした (2026-12-11、下の節)**。もとの依頼の要約: オーナー：公式のめたん VRM の紹介動画 (たぶん MMD のモーション) は「Shosa の動きとは雲泥の違い」。オーナーは **Shosa の規則を作り込む道**を選んだ (モーションのデータの取り込みや機械学習はしない。言葉で書ける良さを残す)。候補：体重の移りと腰の乗り、根本が先で先が遅れるフォロースルー・行き過ぎ、予備動作、部位ごとに着く時刻をずらす・止まっていても揺れる、繰り返しで少し変える (種を決めて)、伸び切らない関節。何も書かなくても良くなるのが望み。詳細は `C:\MyProj\Hanamichi\docs\repro\shosa-requests-2026-12-10-natural-motion.md`。見る譜は Hanamichi の `samples\stage\Zunda-to-Metan-no-Jikoshokai.shosa`。入れたら REQUESTS.md の行を `fixed <commit>` にする (Hanamichi が撮り直してオーナーに見せる)。

## 腕がめり込む: `shoulder.across` と、肩の狭いキャラクターの手拍子 (2026-12-11、DESIGN.md 154・155)

- ユーザー「ずんだもんの両腕が交差してめり込む」。最初に 174 行 (めたんの腕組み) を見て、求解器の場所の表が古い名前 `across.shoulder` のままで `shoulder.across` が自分の肩へ行っていたのを見つけて直した (場所を胸の前の低い所に、右の前腕を前に、肘を下へ。DESIGN.md 154、`9778ba2`)。
- ユーザーが言っていたのは**ずんだもんのソロの `clap:4` (162・164 行)** だった: 肩の狭いキャラクターで手首が入れ違い、プレビューの `meetOwnHands` (`join.js`) がそのまま広げて腕が X になっていた。並べる向きを人形の左右から取るようにした (DESIGN.md 155)。キャラクターで撮って見た (`out\cross\`、骨の向きは `out\cross\hands.cs`、撮影ページに `handDebug=1`)。試験 784 件・拡張 55 件。**ユーザーの目はまだ** (拡張を入れ直して Reload Window)。

## 手で付けた踊りのように: 予備動作・行き過ぎ・根本が先、書いた段も息をする、`life N%` (2026-12-11、DESIGN.md 153、`8d1a18e`)

- Hanamichi の依頼 3 を入れた。何も書かなくても既定で入る。`Motion\Follow.cs` (新しいファイル、`FigureSolver` は `partial`): `Pose(t)` が PoseCore の姿勢の前後 ±0.5 秒 (コマ 35 個) から、予備動作と行き過ぎ (加速度を読む重み、遅い動きにはほとんど効かず `@sharp` に一番効く)、肘が手より先、腰が横へ運ぶと胸が遅れる、を足す。手が体の場所・相手の手・マイク・座って腿にある間は動かさない。脚・腰・足は変えない。ほかに、腕の語の繰り返しを毎回数度ずつ変える (`Varied`、ハッシュ、乱数なし)、方向で送る腕の肘を 12° 曲げたまま (`StraightArm`)、書いた `torso`・`head` も 0.6 倍で息をする (`Solver.cs` の `WrittenLife`。94.1 の「書いた段は変えない」を変えた)。
- **`life N%`** (一番上の行): 0〜200%、既定 100%、`life 0%` は書いた通りだけ (まばたきも無し)。補完・hover・色付け・文法書 (「A body moves as a person's does」) に足し、`docs\GRAMMAR_FOR_LLM.md` を作り直した。CHANGELOG の Unreleased にも。
- **速さの警告 SH2003 は書いた通りの姿勢で測る** (`Posed.Written`)。手持ちの譜 472 本と自己紹介の譜で診断の差 0。試験 783 件 (`FollowTests` 7 つ、`LifeTests` 1 つ書き換え、座る試験は `Solver.Follow(false)` で語を測る)、拡張 55 件。解く時間は大きな譜で +16%。
- 測る道具は `out\follow\` (git に入らない): `probe.cs FILE JOINT FROM TO` (追従のある・なしで関節の道)、`diags.cs FILES…` (診断の差と時間)、`bend.cs`。`dotnet run out\follow\probe.cs -- …` で動く。
- 拡張は入れ直した (Reload Window)。Hanamichi の `REQUESTS.md` の 3 の行は `fixed 8d1a18e` に書き換えた (**Hanamichi のリポジトリにはコミットしていない**: 前の 1・2 と同じく Hanamichi 側が確かめて `done` にしてコミットする)。
- **ユーザーの目はまだ**: Hanamichi が自己紹介を撮り直して見せる。見て強すぎ・弱すぎなら `Follow.cs` の頭の数 (Snap・Spread・SwayLean・VaryMost・SoftElbow) と `WrittenLife` を動かす。**入れていない候補**: 骨盤の傾き (立つ脚の腰が上がる)、拍ごとの自動の上下 (groove)、指の力の抜け、手首の遅れ。オーナーが見た結果で次を決める。

## Hanamichi はキャラクターを Shosa の部品で描く (2026-12-10、DESIGN.md 152)

- Hanamichi の動画の握手がめり込む原因は、Hanamichi のプレビューが 11-23 の写しで `join.js` などが無かったこと。Shosa の拡張が `dist/characters.js` と API (`charactersVersion` 1、`charactersScript`) を出し、Hanamichi のプレビューはそれを読む。無ければ Hanamichi の控え (`tools\sync-shosa-preview.ps1` で作り直す)。**`src/preview` の characters・join・face・hands・touch・juggle・mic・arms・clearance の呼び方を変えたら `library.js` の版を上げ、Hanamichi の `shosaparts.js` の `KNOWN` と合わせる**。中身の直しは Shosa を入れ直すだけで Hanamichi に届く。
- 両方の拡張を入れ直した。**ユーザーの目はまだ**: Hanamichi で `Zunda-to-Metan-no-Jikoshokai` を撮り直して握手を見る。

## 文法書の整理と、腕は頭を通らない (2026-12-08、DESIGN.md 145・146)

- **文法書** (`GrammarDoc.cs`): 2198 行・17.0 万字 → 約 1550 行・11 万字。規則と診断コードは全部残し、重複・理由・経緯・見た目の説明を削った。見出しは全部残した。例 15 個は全部診断なし。書き手の試験 (サブエージェントが文法書だけで 3 本) は 3 本とも最初の `check` で診断なし。指摘のうち落としていた規則 3 つを戻した。残りの指摘は DESIGN.md 145 の最後。
- **腕は頭を通らない** (ユーザー: flow の踊りの `riffClap` で、上で振る腕が首の後ろ側を通る): `Solver.cs` の `ArmOf.ClearOfHead`。方向で決まる腕の線が頭の中心から 15 cm 以内なら、肩を中心に前へ最小限だけ回す。`clapUp` は `up.across(18)` に合わせ直した。**ユーザーの目はまだ**: flow の踊りの 70 行目 `riffClap`、`samples\idol.shosa` の `clapUp`・`rainbowArc`、basics の `bigHeart`。**拡張は入れ直せていない**: `tools\deploy-extension.ps1` の `code --install-extension` が 2 回とも失敗 (パッケージはできている。`-NoPack` で入れるだけをやり直す)。
- 試験 770 件。
- **続き (DESIGN.md 147)**: ユーザー「腕の軸がありえない方向に回転、手のひらは前外側か少し内側」→ 上げた腕の上腕を外へ回す (`ArmOf.Raised`、手のひらは前と外の中間)。両手が重なるときの手のひらの揺れも直した。**残り**: flow の踊りの `riffClap` の手拍子 → 頭の上の振りの移りで、右の上腕の裏返りが 4〜5 個ずつ増えた (全体 81 → 93)。ユーザーの目で見てから、そこを直すか決める。測る道具は `out\palmprobe`。→ ユーザー「もう少し内側に」で 20° にした (DESIGN.md 148)。手のひらは前・少し外、flow の裏返りは 63 (前より少ない)。**ユーザーの目はまだ**。

## 相手の所まで歩く `go.b` (2026-12-10、DESIGN.md 151)

- ユーザーの依頼で新しい語。`steps { go.b:4 }` で b の前 0.9 m (`go.b(1.2m)`) まで歩き、向き合う。二人とも歩けば真ん中で出会う。試験 776 件。**ユーザーの目はまだ** (Hanamichi の譜の Bridge は今の書き方のまま。書き換えるなら `go.metan` / `go.zunda`)。

## 握手は手のひらどうし (2026-12-10、DESIGN.md 150)

- ユーザー: 同じ譜の 190 行目あたりで、握手の手がめり込む。→ ソルバーは手首を自分の方へ 7 cm・自分の側へ 2.5 cm、プレビュー (`join.js`) は腰を結ぶ線から横を決めて各手を自分の側へ。手は横に重なって握手の形。指は握らない。**ユーザーの目はまだ**。

## 首は 55° まで、残りは目で (2026-12-10、DESIGN.md 149)

- ユーザー: Hanamichi の `samples\stage\Zunda-to-Metan-no-Jikoshokai.shosa` で、ずんだもんがめたんを見る首が 90° 横を向く。→ 首は胸に対して 40° から頭打ち、最大 55°。残りはクリップの `eyes` (度) で、プレビューが VRM の目を横へ向ける。書き手が `shoulders` をひねればその分遠くを向ける。試験 772 件。**ユーザーの目はまだ** (Reload Window して、その 146 行目あたり)。

## Claude Code 向けの MCP サーバー `shosa mcp` と登録の確認 (2026-12-07、DESIGN.md 144)

Lily# のセッション経由のユーザーの依頼「MCP サーバーは確認を取ったうえで自動で入れる。Soro と動作を揃えて」。Shosa に MCP サーバーが無かったので、作るかをユーザーに聞き「作り、登録も揃える」になった。

- `shosa mcp` (`Shosa.Core\Ai\McpServer.cs`): 道具 5 つ (Copilot 向けの 6 つから `shosa_edit` を除く)。拡張 `aiSetup.ts`・`aiSetupCore.ts` は Lily# の写し: `onStartupFinished`、5 秒後に 1 回だけ Add / Not Now / Don't Ask Again、起動を確かめてから `claude mcp add --scope user shosa -- <server\shosa.exe> mcp`、更新で登録し直す、Add・Remove のコマンド。**言語サーバーは `.shosa` が開いたとき (か、道具の頼み) だけ起こすように変えた** (`extension.ts` の `start`)。
- 試験 C# 769 件、拡張 45 件、`tools\test-extension-host.ps1 -Repository` も全部 ok (前に動かなかった件は今回は動いた)。拡張は入れ直した。
- 2026-12-08: サーバーは `%LOCALAPPDATA%\Shosa\mcp` に写して登録する (拡張のフォルダーを登録していたら、Claude Code が動かす `shosa.exe mcp` が拡張の更新を EPERM で止めた。DESIGN.md 144 の追記 2)。**ユーザーの目はまだ**: Reload Window の後、`claude mcp get shosa` の Command が `…\AppData\Local\Shosa\mcp\shosa.exe` に変わるか。
- **ユーザーの目はまだ**: Reload Window の 5 秒後に質問が出るか、Add で登録され、新しく起動した Claude Code の `/mcp` に shosa が出るか (開いたままの Claude Code は起動後に足されたサーバーを出さない: 2026-12-08 にユーザーが Lily# で試した)。開発の deploy は版が 0.3.0 のままなので、Not Now を選ぶと次の版まで聞かれない (コマンドの Add で登録できる)。
- Lily# のセッションに結果を返した。2026-12-08 の追記: 「登録済み」の記録を起動のたびに Claude Code の一覧と照らし、外から消されていたら忘れてもう一度だけ尋ねる (DESIGN.md 144 の最後)。

## 書き手の試験 (新しい 4 つの語) と、腕の道が 1 コマで入れ替わる誤り (2026-11-28 の 5 つ目のセッション、DESIGN.md 136)

見本 4 つの感想を待つ間に、候補の 1 つ目をした (試験 C# 759 件、拡張 38 件)。

- **書き手の試験**: サブエージェントが文法書・ガイド・`shosa song` だけで、`samples\hello.lys` の写しに「かわいいアイドルのデュエット」を書いた (頼み方は Add a Dance… の文面、新しい語の名前は出さない)。**4 つとも使った** (`shosa:idol`、`formation`・`go`、`face`、`neighbor.hand(.high)`)、`check` 7 回で no problems。踊りは `out\writer\song.shosa` (git に入らない。モデルはずんだもんとずん子): **ユーザーがプレビューで見る候補** (AI が書くとこうなる、の実物)。
- **見つけて直した誤り (136.1)**: お辞儀から起きる間に腹から頭上のつなぐ手へ行く腕が、背中側の道から胸の前の道へ 1 コマで移る (SH2003「23 m/s」、時間を足しても直らない)。原因は `FigureSolver.Blend(Vec3…)` の「cos < −0.98 なら前を回る」の 1 本の線。−0.93〜−0.98 の帯で 2 つの道を混ぜるようにした (`OppositeFrom`)。既存の 244 譜で変わるのは `samples\floor.shosa` (最大 5 cm) と `out\snag\` だけ (控え `out\pv\corpus-pre136`)。帯を −0.80 まで広げると `fighter` などに新しい SH2003 が出て試験が 3 件落ちる: 広げない。
- **文書に足した (136.2)**: `face` の段は型のポーズの顔を隠す → ポーズの下は `skip`、後で顔つきを書き直す (書き直さないとウインクが残る)。文法書とガイド (生成し直した)。
- **直していない指摘**は DESIGN.md 136.2 の (a)〜(h)。中で効きそうなもの: ポーズのウインクが次の顔の語まで残る罠 (語の終わりで目だけ戻すか)、踊り手どうしの腕の当たりを見ていない、文法書が長くて 1 回で読めない (2100 行)。
- **Orecchiante から質問が来ていた** (`docs\repro\ORECCHIANTE-REQUESTS.md` の 1 の行の頭: 聞き取ったかな (母音 7 割) は口に「ら」より良いか): 答えを同じ行に書いた。口には良い、ただし `shosa song` が歌詞として AI に渡すので `lysc timeline` で聞き取りと分かる印が要る。**印の形が決まったら Shosa 側を直す** (口には使う、`shosa song` は字を出さない)。
- **測る道具** (git に入らない `out\writer\`): `diff.ps1 FILE` (入れてある拡張の `shosa.exe` と `Shosa.Cli\bin\Debug` の 2 つで `clip` を出し、関節ごとに どれだけ・どの拍で動いたか、速さの前後)。再現の譜 `r.shosa` (2 人・1 小節)、`b.shosa` (書き手の最初の書き方)。
- **ユーザーが `out\writer\song.shosa` を見て 2 つ (同じ日、DESIGN.md 137)**: (1) 「`thanks` で 2 人が離れていて手が合わない、意図通り？」→ プレビューの誤りだった: キャラクターの歩いた距離を脚の比で縮めていて (中心はクリップの最初のコマ)、脚の短いずんだもん (0.86) は 1.55 m 歩いて 0.22 m 手前で止まっていた。`characters.js` の `place` を「その時に立っている所 (`standingAt`: 人形の腰の前後 1 秒の平均) を中心に縮める」に直した。**場所から場所へ歩く間は足が少し滑る** (絵では見ていない: ユーザーの目で)。(2) 「`hookA` の直前に手を構えて止まるのがおかしい、すぐゆっくり開いて開ききって止まるのが良い」→ `hookA` と `thanks` を直し、ガイドの「つまずき」に「準備の形を保たない」を足した。続けて (3) 「身長が違うのでやはり合わない」→ `join.js` の出会う所を、両方の腕が届く一番近い所にした (高い方の手が低い方へ下りる、DESIGN.md 138。手首の間 0.17 → 0.05 m)。(4) 「`clapUp` で手が叩けていない」「`hookB` のひざが短い周期でガクガクする」→ 型 `clapUp` の腕を直し (人形で 12 → 5 cm)、プレビューに自分の両手を合わせる `meetOwnHands` を足した (人形の両手首が近い所ではキャラクターも同じ間隔に)。`hookB` は `bounce:2` (4 拍の型を 2 拍に縮めて倍速) が原因で、拍ごとの `height` に書き直し、`bounce` の注に「縮めない」と書いた (DESIGN.md 139)。拡張は入れ直した。
- **`idol` はいったん良し (ユーザー、2026-11-28)**: 「まだまだ直そうと思えばいくらでもできそうだけど、いったんこれで良しとする」。こちらからは追わない。
- **`face` は「これで良い」(ユーザー、2026-11-28)。`formation` は「狭くて窮屈、輪を描いて移る所がカクカク、もっと大きく円を」** → 新しい語 `go.NAME.right(…)`・`.left(…)` (歩く人自身の右・左へ道をふくらませる。全員が同じ語で次の場所へ歩くと 1 つの輪) を入れ、見本を半径 1.3 m の輪を 8 拍ずつ 2 回まわる形に書き直した (DESIGN.md 140)。**ユーザーの目はまだ**。気づき: 8 拍の歩が 1 拍 1 歩のままで、長い道は SH2026 になる (1 拍 2 歩を選ばない。未調査)。
- **`holding-hands`: 「つながない方の手が、透明な誰かと手をつなごうとしているように見える」(ユーザー、同じ日)** → 列の端の、隣がいない側の腕は下がる (誰も書いていない腕と同じ)。`.high` のときだけ開いて上がる (DESIGN.md 141)。続けて「お辞儀で首が垂直のまま、顔も胴と同じ角度で下を」→ 型 `curtainCall`・`idolBow` に `head { … fwd.down(40) … }` を足し、ガイドの「つまずき」に「お辞儀は頭も一緒に」を足した (141.1)。ユーザー: 「良くなった。あとは、おじぎするときに上に挙げた手も同じ角度で前に傾けて」→ 頭の上の出会う所と端の上げた腕を、胸の傾きに沿わせた (141.2)。ユーザーが見て「良くなった」(`holding-hands` はここまで)。
- **`formation` は「良くなった」(ユーザー、2026-11-28)。足の滑り (137) は「今の状態はまあ受け入れ可能だけど、これ以上滑る距離が大きくなると不自然になるだろう」**: 脚の比が 0.86 より離れたキャラクターや、もっと長い歩では目立つ、という見立て。いまは追わない。直すなら、歩く間は歩数を増やす (キャラクターの歩幅で人形の道を歩き直す) 方向。
- **目の語を 2 種類に分けた (ユーザーの案、DESIGN.md 142)**: 続く目 `closed`・`closedLeft`・`closedRight`・`open` と、ひとりでに終わる目 `winkLeft`・`winkRight`・`blink` (拍に閉じて 0.4 秒ほどで開く)。前の `wink…` は「閉じた状態」だった。ポーズのウインクが残る罠は無くなった。**ユーザーの目はまだ**。
- **リリース前の 2 つは済んだ (6 つ目のセッション、DESIGN.md 143)**: (1) `go` の歩数は読み違いだった: SH2026 が出ていたのは 8 拍の輪ではなく 4 拍で 3 m 歩く `go.home` (秒速 1.5 m、警告は正しい)。文面に秒と速さを足した。(2) 縮めた型の警告 SH1046: 内蔵の型の move を半分以下の長さで譜に直接書くと言う (自分で書いた型・部品ファイルの型は言わない: fighter の速い `jab` は意図)。試験 762 件。拡張は入れ直していない (警告が見えるのは次に入れたとき)。
- **次の一手**: 候補 (ユーザーに聞く): 0.4.0 のリリース (CHANGELOG の Unreleased に 4 つと直し 2 つ、警告 1 つ)、曲 → 歌 → 踊り → 動画の導線を実機で通す (第 2〜4 段はユーザーの実機がまだ)、136.2 の残り (踊り手どうしの腕の当たり、文法書が長い 2100 行、など)。

## 手をつなぐ: `b.rightHand` と `neighbor.hand` (2026-11-28 の 4 つ目のセッション、DESIGN.md 134)

アイドルの振付の穴の最後の 1 つ。ユーザーの 3 つの見本 (`face`・`formation`・`idol`) の感想はまだ届いていないので、先にこちらを入れた (試験 C# 757 件、拡張 38 件。**ユーザーの目はまだ**)。

- **文法**: 相手のどちらの手かを言う `ROLE.leftHand`・`ROLE.rightHand` (横並びの内側の手: `a { leftArm { b.rightHand.low:2 then:6 } }` と `b { rightArm { a.leftHand.low:2 then:6 } }`。向き合って両手も)。`hand` (同じ側 = 握手) はそのまま。1 つの役を何人も踊る列は **`neighbor`** (その腕の側でいちばん近い踊り手、役を問わない): `line { arms { neighbor.hand:2 then:2 neighbor.hand.high:2 then:2 down:2 } }`。書かない高さは腰の横、`.mid`・`.high`。`neighbor.shoulder` は隣の肩に手。**列の端 (その側に誰もいない) は、隣がいたら出会う所へ手が行く** (警告なし)。つないだ手は `then` の間、歩いても揺れてもお辞儀しても付いていく。
- **道**: `Vocabulary.Parts`・`Neighbor`・`NeighborParts`・`HandSide` → `Binder.BindGesture` (`Seg.Neighbor`、鏡写しで左右の手も入れ替え) → `Solver` の `Aim`・`NeighborAt`・`PlaceAt`・`Meeting`・`HandFor` → クリップの `join` (`Solver.Joins`) → プレビュー `preview\join.js` (キャラクター 2 体の手首を寄せる。`characters.pose` は 骨 → 手をつなぐ → 残り の 3 段になった)。
- **前からの誤りを 1 つ直した**: 2 人が同時に手を放すと、互いに「下りていく相手の手」を追い、高く上げた手から `down` で上腕が 1 コマで 131 度回った。握手・ハイタッチも同じ作りだった。相手も放しているときは、出会っていた所から離れる。
- **型**: `shosa:idol` に `curtainCall` (8 拍: 手を取る → 頭の上 → その下でお辞儀 → 放す)。30 個になった。
- **見てほしい**: `samples\holding-hands.shosa` (篠・ずん子・sample の 3 人: 手を取る → 揺れる → 前へ歩く → 戻って放す → `curtainCall`) をプレビューで: 手のつながり方 (手首は 8 cm ほど離し、手のひらが重なる)、放すときの腕、上げた手の形。背丈の違う 3 体は `out\hands\line-vrm.shosa` (git に入らない)。拡張は入れ直した (各ウィンドウで Reload Window)。
- **測る・撮る道具** (git に入らない `out\hands\`): `show.ps1 FILE 2,4,6` (`check`、拍ごとの両手の場所、`join` の一覧)、撮るのは `.\out\pv\run-shots.ps1 -Shosa samples\holding-hands.shosa -Beats '3,6,10,19,20.5,23' -Out out\hands\shots-sample -Cam '0,1.3,3.6' -At '0,1.0,0.4'` (`-Query '&noJoin=1'` で寄せる前、`'&joinDebug=1'` で手首の場所が `server.log` に)。**ハーネスは `dist\preview.js` を読む: プレビューを直したら先に `editors\vscode` で `npm run build`。**
- **書いて分かった**: 段の最初の語は「もう済んだ」なので、`leftArm { b.rightHand.low:2 … }` と書き出すと 0 拍目からつないでいる (取りに行くのを見せるなら `down:2` を前に)。`then` は前の語の長さだけ保ち、自分の長さで次へ移る。
- **まだ** (134.5): 指は握らない、書き出し (`.vrma`・glTF・BVH) は寄せない (体格の違うキャラクターでは他のビューアーで手が離れる)、腰に手・ひじを組む・輪になる、は無い。
- **ユーザーが見本を見て 2 つ (同じ日、DESIGN.md 135)**: (1) **つないだ手は相手へ向く**。「手を挙げるところは手のひらを隣の figure へ」「距離を合わせるだけで十分なのか」→ 手のひらの向きをソルバーに入れた (`Skeleton.HandTurn.Meet`、`HandsAt` の `Meets`、`JoinsHands`)。もう向いている分だけ回すので、上げた手は合い、腰の横の手は腕のまま。`hands` の行が言えば行が勝つ。型に `hands { …palm(side) }` を書く手は取らない (途中で手の骨が 1 コマ 100 度回る)。(2) `face` の段の名前の色付けが漏れていた → tmLanguage に足した。**「外側」を客席側と読み違えて 1 往復した: 向きの言葉は、誰から見てかを先に確かめる。**
- **次の一手**: → 書き手の試験は済み (上の節)。アイドルの振付の穴 4 つ (表情・隊形・定番の語彙・手をつなぐ) は全部入った。次は、**ユーザーが 4 つの見本 (`face`・`formation`・`idol`・`holding-hands`) を見た結果で直す**。その後の候補 (ユーザーに聞く): Add a Dance… で AI が新しい語 (型 `idol`・`formation`・`face`・`neighbor`) を実際に使うかの書き手の試験、0.4.0 のリリース (CHANGELOG の Unreleased に 4 つ)、曲 → 歌 → 踊り → 動画の導線を実機で通す (第 2〜4 段はユーザーの実機がまだ)。

## 定番の振りの語彙: 型 `shosa:idol` (2026-11-28 の 3 つ目のセッション、DESIGN.md 133)

ユーザーに残りの穴 2 つを聞き、**定番の振りの語彙**が選ばれた。入れた (`d490ff2`。試験 C# 731 件、拡張 38 件。**ユーザーの目はまだ**)。

- **何か**: 内蔵の型の 6 つ目 `using "shosa:idol"` (`Shosa.Core\Library\idol.shosa`、29 個)。ポーズ 11 (`peaceEye` `heartHands` `cheekPoint` `catPaws` `saluteWink` `wish` `earListen` `handOnHeart` `callOut` `fistUp` `idolFinish`)、足 3 (`bunnyHop` `cuteBounce` `starJump`)、腕・手・頭・顔 12 (`blowKiss` `beckon` `twoHandWave` `twinkle` `pointAround` `rainbowArc` `clapUp` `cuteSway` `armSwing` `fistPump` `heartBeat` `idolBow`)、組み合わせ 3 (`idolTurn` `loveCombo` `callCombo`)。指と表情も型が書く。足の型は basics のまま (idol はその上に重ねる)。
- **型を足すときに直す所** (今回の全部): `Library\NAME.shosa` を置く (csproj の glob が埋め込む) → `LibraryTests` の `Styles` と SH1039 の文言 → `ChoreographyDoc.cs` の STYLE → `GrammarDoc.cs` の「Files of parts」→ `shosa guide -o docs\CHOREOGRAPHY_FOR_LLM.md` と `shosa grammar -o docs\GRAMMAR_FOR_LLM.md` → `editors\vscode\package.json` の `shosa_guide` の説明 2 か所と `hosttest\index.cjs`。
- **型を書くときの決まり (当たったもの、133)**: `fingers(…)` は前腕から 80 度以内に (頭の上の手に `fingers(up)` は、ひじを外へ出して前腕を上へ向ける)、続く形で手のひらを裏返さない (`palm(fwd)` → `palm(back)`): どちらも次の形への途中で手の骨が 1 コマで 100 度以上回る。遠い形からの `@sharp` は前の型しだいで SH2003: `then:1/2` で待って半拍で行く。手と顔は次の語まで残るので、ポーズはどれも顔を書く。
- **見てほしい**: `samples\idol.shosa` (ずん子、16 小節 31 秒、basics の足に idol を重ねる) をプレビューで: ポーズが読めるか (`cheekPoint` の指は小さい、`callOut` の手は頬に近い)、動きの途中、ウインクの長さ。拡張は入れ直した (サーバー 2026-11-28 07:15。各ウィンドウで Reload Window)。
- **撮り方** (git に入らない `out\idol\`): `all.shosa` (29 個を順に、続けて `@mirror`)、`looks.shosa` (ずん子で前半だけ)、`.\out\pv\run-shots.ps1 -Shosa out\idol\looks.shosa -Beats '0,1,2' -Out out\idol\shots-x -Cam '0,1.4,0.95' -At '0,1.33,0'` (顔と手の寄り。全身は `-Cam '0,1.2,2.1' -At '0,1.1,0'`)、並べるのは `out\mocap\venv\Scripts\python.exe out\face\tile.py DIR OUT.png` (`py` には PIL が無い)。
- **まだ**: Add a Dance… で AI がこの型を選んで言葉に置くか (書き手の試験をしていない)。ずん子以外の体格。絵は止め絵だけで、動きは見ていない。
- **次の一手**: → 手をつなぐのは済み (上の節)。

## 隊形の移動: `formation` と `go` (2026-11-28 の 2 つ目のセッション、DESIGN.md 132)

ユーザーに残りの穴 3 つを聞き、**隊形の移動**が選ばれた。入れた (試験 C# 720 件。**ユーザーの目はまだ**)。

- **文法**: 一番上に `formation vee { alice at 0 0.8  bob at -1 -0.4  carol at 1 -0.4 }` (踊り手の名前と場所、dancer の行の `at` と同じ)。`steps` の語 `go.vee` で、その役の踊り手がそれぞれ**自分の場所**へ歩き、書いた拍に足を揃えて立つ (歩くのは前の語の時間: `then:4 | go.vee:4 |`)。`go.home` は各自の `at`。`go.vee.front` / `.back` (客席側・奥へふくらむ道)、`go.vee.steps(8)` (歩数)。段の最初の語ならその隊形で始まる。
- **歩はソルバーが作る** (`Solver.cs` の `Play` の中の `Walk`): 近ければ正面を向いたまま 1 拍 1 歩 (前・後ろ・横はグレープバイン)、遠ければ**進む方へ向き直って歩き、着く前に正面へ戻る** (1 拍 2 歩まで)。歩幅が速さに対して長すぎると SH2026 (「もっと時間を」)。
- **すれ違いは自動** (`Solver.Passing`): 道が交わる踊り手は各自の右へよけ、立っている人は避けて通る。書き手が `front`・`back` を書いた道は動かさない。
- **道**: `Parser.ParseFormation` → `Binder` (`_formations`、`BindSupport` の `case "go"`、誤りは SH1045) → IR の `Seg` (`Kind = "go"`、`ToX` `ToZ` `Bow` `Steps`) → ソルバーが歩に展開。補完・hover は `Shosa.Lsp\Words.cs`、色付けは `shosa.tmLanguage.json`。
- **見てほしい**: `samples\formation.shosa` (3 人: 一列 → V 字 → 入れ替え → 元へ。モデルは `samples\models\` の zunko・shino・sample) をプレビューで: 向き直って歩く見え方、すれ違い、着く拍に正面で立つこと。拡張は入れ直した (各ウィンドウで Reload Window)。
- **測る道具** (git に入らない `out\formation\`): `where.ps1 FILE 0,8,16` (拍ごとの腰と足首の場所、踊り手どうしの最短距離)、`leg.cs` (1 本の脚の関節をコマごとに)。骨の反転は `dotnet run tools\flips.cs -- FILE`。
- **書いて分かった (前からのソルバーの限界、132.2)**: テンポ 120 の半拍の歩は、前へ 0.5 m はきれいだが、**後ろ 0.5 m・横のグレープバイン・前 0.7 m は手書きの譜でも脚が跳ねる** (体が先へ行き、残った足が引ったくられる)。`go` は向き直る歩でこれを避けている。直していない。
- **まだ** (132.5): 正面を向いたまま遠くへ・走る・回りながら移る、着いた所で別の向き (`turn` を後ろに書く)、座標を直接書く `go`、3 人以上が真ん中で交わるときのよけ方は局所的 (腰どうし 0.5 m まで近づく)。
- **次の一手**: → 定番の振りの語彙は済み (上の節)。CHANGELOG は Unreleased の節に書いた。

## 表情: `face` の段と自動のまばたき (2026-11-28、DESIGN.md 131)

ユーザーに「アイドルの振付の穴のどれから」を聞き、**表情**が選ばれた。入れた (試験 C# 685 件、拡張 38 件。**ユーザーの目はまだ**)。

- **文法**: `face { smile(50):4 | smile(50):2 smile(60).winkRight:1 smile(50):1 | then:2 surprised:2 | smile:4 | }`。語は「顔つき (`neutral` `smile` `sad` `angry` `relaxed` `surprised`)、それから目 (`closed` `winkLeft` `winkRight`)」、かっこはパーセント。語は顔の全部 (ウインクの前後に顔つきを書き直す)。拍にその顔で、変わるのは直前の 0.2 秒 (目は 0.08 秒): 身ぶりのように前の語の時間を全部は使わない。`@` は `@mirror` だけ。予約語ではなく、`pose`・`move` に書ける。
- **自動のまばたき**: 書かなくても 2.2〜5.4 秒おき、踊り手ごとに別の時刻 (名前のハッシュ)。段が目を閉じている間はしない。`Solver.LifeOn` と同じスイッチ (試験では切れている)。
- **道**: `Shosa.Core\Motion\Face.cs` → `ClipFigure.Face` (7 つ: happy angry sad relaxed surprised blinkLeft blinkRight。JSON の `face` はモデルのある踊り手だけ) → プレビュー `preview\face.js`・MP4、`.vrma` は表情ノード 7 つ。
- **笑顔 + ウインクでまぶたが頬を突き抜けた件** (ずん子): プレビューがモデルを 1 回測り (顔つきのモーフをまばたきのモーフへ射影)、目は顔つきが残した分までしか閉じない。4 体 (ずん子・篠・pixiv のサンプル・ずんだもん) の 8 つの顔を撮って見た (`out\face\*.png`、譜 `out\face\looks.shosa`、撮り方は `out\pv\run-shots.ps1 … -Cam '0,1.42,0.55' -At '0,1.40,0'`、ずんだもんは高さ 1.14)。歌う口は笑顔の下でも動く (`out\face\sing.png`)。
- **見てほしい**: `samples\face.shosa` (モデルは `samples\models\zunko.vrm`) をプレビューで: まばたきの頻度と速さ、顔の変わる速さ、`smile(50)` の目の細まり方。`hello.shosa` などの既存の譜も、モデルがあればまばたきする。拡張は入れ直した (各ウィンドウで Reload Window)。
- **まだ** (131.6): `.vrma` の目は書いたまま (モデルを知らないので引き算なし: 他のビューアーで笑顔 + ウインクが崩れうる)、`check --at` と連続写真に顔はない、目線・眉だけ・ゆっくり変わる顔の語はない。
- **書いて分かった**: 見本で手を `head` から `chest` へ 2 拍で移すと手首が 1 コマで 96〜128 度回り `No_bone_flips` が落ちた (129 の残りの種類 (5))。見本は腕を `side.up(20).bent(40)` にして避けた。直していない。
- **次の一手**: → 隊形の移動は済み (上の節)。

## 0.3.0 を出す直前 (2026-11-27 の 8 つ目のセッション)

- ★ **0.3.0 は出た (2026-11-27 14:41Z)**: タグ `v0.3.0` = `d451f11`。Release の run 46017479903 は試験・pack・GitHub のリリース (`shosa-win32-x64-0.3.0.vsix`、38 MB)・Marketplace まで緑。Marketplace に **Shosa 3D Choreographer 0.3.0** (`yotsuda.shosa`、win32-x64) が載っているのを `vsce show` で見た。下の「残り (ユーザーの手)」と「README の案 (未コミット)」は済み。**まだ**: Marketplace から入れて動かすこと (ユーザーの PC の拡張は `deploy-extension.ps1` で入れたもの)、Lily# の Install Shosa の導線 (第 3 段) を実物で。次の版からは CHANGELOG に Unreleased の節を作って書く。

- **下の節で「未コミット」と書いてあるものは全部コミットした**: `058a480` (mocap の道具 3 つ)、`8c7225a` (`quality`、曲線の `@through`、得意分野を絞る決定、`break-set` の移動、`floor-lyric` の削除)。試験 659 件、拡張 38 件、`tools\pack-extension.ps1` (36.2 MB) まで通した。main は origin より 9 つ先 (push はユーザー)。
- **Lily# 0.18.0 は出ている** (GitHub のリリース 2026-11-27 06:55Z、Release の run は緑)。出す順の前提は満たした。この PC の Lily# の拡張はまだ 0.17.1 (フォルダー名 0.16.0): 歌詞まわりをユーザーが試すなら先に更新。
- **README に募集の節の案を書いた (未コミット、文面はユーザーが見てから)**: 「What it is for」の末尾に得意分野 (拍にポーズを決める踊り、ballet・break は実験的)、Status の後ろに「Help wanted, most of all from people who dance」(型の直し・見本の踊り・`quality` の残りの質・mocap との比べ、issue も歓迎)。Trying it の拡張の名前を **Shosa 3D Choreographer** に。
- **残り (ユーザーの手)**: README の文面を決める → コミット → `git push` → `git tag v0.3.0` → `git push origin v0.3.0` (Release が試験・pack・GitHub のリリース・Marketplace)。CHANGELOG の日付は 2026-11-27: 出す日が変われば直す (Release は版と CHANGELOG の頭の節を確かめる)。
- **VRM は同梱しない (ユーザー決定)**: 使ってもらう道は Marketplace で、clone ではない。入手先は拡張の README の「Where to get a character」(VRM 仕様のサンプル 2 体は確かめた。VRoid Hub は自動の取得が 403、VRoid Studio の URL は未確認、Seed-san は Shosa で動かしていない)。`samples\juggle.shosa` のモデルは `"models/…"` に。**気づき**: Marketplace から入れた人の手元に `samples\` は無く、拡張の README から `hello.shosa` への道が無い (GitHub の samples へのリンクを足すかはユーザーに聞いている)。
- **設定 `shosa.models.folder` からプレビューが着せる道を、実際の VS Code で通した**: `tools\test-extension-host.ps1 -Repository` は VS Code 1.148.0 で動く (31 件 ok。2026-11-26 の「動かない」は再現せず。**報告なしで終わるときは `node --check editors\vscode\hosttest\index.cjs` を先に**: 構文の誤りだと試験が走らず報告が無い)。足した試験 2 つ: 設定のフォルダーにしかないモデルをページが着せる (この PC の `sample.vrm` で `dressed`。無い PC では空のファイルで「届いた」ことだけ見る: その枝は走らせていない)、どちらにも無いモデルは探した 2 か所を言う。そのための内部コマンド `shosa.reportCharacters` (パレットに出ない。ページの `characters.report()` を返す)。
- **出した後の次の一手**: アイドルの振付の穴 (ROADMAP 2 節の頭): 横並びで内側の手をつなぐ、曲線・隊形の移動、定番の振りの語彙、表情。どれからかはユーザーに聞く。→ 表情は済み (上の節)。

## 実際のダンスを学ぶ教材: CMU のモーションキャプチャ (2026-11-27 の 6 つ目のセッション)

ユーザーが `samples\dances\` の 4 本を見た: 「finger-pop だけは使えそう。break-set も ballet-variation もまったく実際のダンスに似ていない。floor-lyric はどういう場合に使うのか分からない、ちょっと卑猥。ブレイクダンスとバレエは、あなたが実際のダンスを学ぶ必要がある。方法を探して」。

- **見つけた方法**: CMU Graphics Lab Motion Capture Database (<http://mocap.cs.cmu.edu>、https は証明書の誤りで落ちる → http)。FAQ: 「may be copied, modified, or redistributed without permission」。ASF (骨) + AMC (角度)、120 fps、長さはインチ × `:units length`。
  - **被験者 85 (jumps; flips; breakdance)** 15 本 (2〜37 秒): 03・11 UpRightSequence、04 FancyFootWork、05 HandStandKicks、06 KickFlip、08 Helicopter、09 motorcycle pose、10 EndofBreakDance、12 LongSequenceGood (37 秒)、14 BreakSequencewithFlips。
  - **被験者 05 (modern dance)** 02〜20 の 19 本 (4〜15 秒): ピルエット、アラベスク、アティチュード、ジュテ、グラン・ジュテ・アン・トゥールナン、グリッサード、ロン・ド・ジャンブ、ルティレ、タンデュ。**クラシックバレエそのものではない** (ポワントもアントルシャなどの打つ跳躍も無い)。被験者 49 の 06〜08 は側転。
  - 置き場所は `out\mocap\cmu\{05,49,85}\` (git に入らない。消えたら `http://mocap.cs.cmu.edu/subjects/85/85.asf`・`85_08.amc` の形で落とし直す)。
- **見る道具** `tools\amc_sheet.py` (未コミット): `out\mocap\venv\Scripts\python.exe tools\amc_sheet.py out\mocap\cmu\85\85.asf out\mocap\cmu\85\85_08.amc out\mocap\sheets\x.png --from 4.5 --to 8 --n 8` → 正面と横の棒人形の連続写真 (赤が踊り手の左)。venv は numpy と pillow だけ。2 枚 (85_08、05_07) を見て、姿勢が読めることは確かめた。
- **モーキャプを .shosa に書き写す道具 `tools\amc2shosa.py`** (同じセッション。ユーザー: 「png だと品質を評価できない。.shosa で書けるかな」。`floor-lyric.shosa` は消した: `git rm` と `StillFlipping` の 1 行。未コミット): `out\mocap\venv\Scripts\python.exe tools\amc2shosa.py out\mocap\cmu\05\05.asf out\mocap\cmu\05\05_07.amc out\mocap\shosa\05_07.shosa [--from 秒] [--to 秒] [--tempo 120] [--step 1/2] [--model PATH]`。半拍 (0.25 秒) ごとに関節を読み、`steps` (着いた足を他方の足から `fwd/back/side/across` のメートルで、腰の向きの変化を `@turn`・`turn`、脚を上げる前の `shift`)・`height`・`leftLeg`/`rightLeg` (片足で立つ間の上げた脚)・`torso`・`head`・両腕 (`bent`・`elbow`) を書く。読む部品は `tools\amc_lib.py` (`amc_sheet.py` も使う)。
  - 結果は `out\mocap\shosa\` に 22 本 (被験者 05 の 19 本と 85 の 03・04・11。モデルはずん子): **エラーなしが 15 本**、SH2004 (脚が上がるとき他方が体重を持っていない) が残るのが 7 本 (05_10・13・15・18・20、85_03・11)。警告は SH2003 (足が速すぎる) だけ。05_07 は Shosa の連続写真 (`05_07-sheet.png`) と元 (`out\mocap\sheets\05_07-20.png`) を見比べた: 腕の開き、脚を横へ上げて上体を倒す所は分かる。**粗い所**: 終わりの「後ろの脚を曲げてつま先で立つ」が棒立ちになる、跳躍 (両足が浮く) は書いていない、肩と腰のひねり (`shoulders`・`hips`) は書いていない、頭の上下は収録の中央値を水平とみなす推定、床の動き (手・背・頭で支える) は書けない (85 の 05〜10・12〜14 はまだ)。**ユーザーの目はまだ**。
  - **なめらかにした (同じセッション)**: ユーザーが見た: 「体の動きはぎこちないので、このままは使えないが、体の形はさっきよりはまとも。なめらかに動くように調整して、いったん完了とするしかない。あとは PR を募るのが現実的な落としどころ」。測ると (`out\mocap\smooth.py`: `shosa clip` の手・頭・腰・足首の加速度)、半拍ごとの語では手が 20〜25 m/s² で収録 (9〜12) の約 2 倍。`@through`・角度の刻み・ひじの向きは効かず、**効いたのは語の間隔**: 1 拍ごと (0.5 秒) で 12.7、腰 3.4。既定を変えた: `--step 1`、関節は 1 語ぶんの時間の平均 (`--smooth 1`)、体の向きは前後 0.5 秒の平均 (`--calm 0.5`、歩きの腰の振れを向きにしない)、`--turn 10`、間の語に `@through`。22 本を出し直した: エラーなし 16 本。SH2004 が残った 6 本 (05_08・09・10・13、85_03・11) は `--no-legs` (上げた脚の行なし) で出してある。**なめらかさは数で見ただけ、ユーザーの目はまだ**。細かい動き (0.5 秒より速いもの) は落ちる。
  - **ここでいったん完了** (ユーザー)。ブレイクとバレエの型・見本の質は、PR を募る方向。README などに募集を書くかは未着手 (文面はユーザーと)。
- ★ **ダンスの質はここで止める (ユーザーの決定、2026-11-27 の 7 つ目のセッションの終わり)**: `quality` と曲線の `@through` を見て: 「最初のバージョンよりはスムーズになっている気がするが、利用可能な水準に引き上げるのはかなり難しい。ジャグリングの takeouts を見られるまで直すのにかなり時間がかかった。今回追加したダンスの動作それぞれを同じ水準まで直すのは不可能に思える。Shosa あるいは Lily# のユーザーを増やすことを導線にして、PR を待つ方が現実的」。→ ブレイク・バレエの型と見本、mocap の譜、半拍の粗さの原因は、こちらからは追わない。次は使う人を増やす側 (リリース、README の募集の文面はユーザーと)。**続けて決めた (同日、ROADMAP 2 節の頭)**: 拍にポーズを決める踊り (アイドルの振付) に特化し、バレエ・ブレイクの文法はいまは足さない。型 `shosa:ballet`・`shosa:break` は「実験的」と明記 (ファイルの頭・ガイド・文法書・CHANGELOG。ガイドは、頼まれたときだけ使い、粗いと伝えるよう言う)。`break-set.shosa` は `Shosa.Tests\dances\` へ (骨の反転を見張る試験用。`Samples.PathOf`。`tools\flips.cs` に渡すパスもそこ)、`ballet-variation.shosa` はユーザーが見本に戻した (「ちょっといい線いっていた。初心者がバレエの練習を始めた、くらいに見えなくもない」)。次に力を入れるならアイドルの振付の穴 (手をつなぐ、隊形の移動、定番の語彙、表情)。試験 659 件、続けて (3) 「身長が違うのでやはり合わない」→ `join.js` の出会う所を、両方の腕が届く一番近い所にした (高い方の手が低い方へ下りる、DESIGN.md 138。手首の間 0.17 → 0.05 m)。(4) 「`clapUp` で手が叩けていない」「`hookB` のひざが短い周期でガクガクする」→ 型 `clapUp` の腕を直し (人形で 12 → 5 cm)、プレビューに自分の両手を合わせる `meetOwnHands` を足した (人形の両手首が近い所ではキャラクターも同じ間隔に)。`hookB` は `bounce:2` (4 拍の型を 2 拍に縮めて倍速) が原因で、拍ごとの `height` に書き直し、`bounce` の注に「縮めない」と書いた (DESIGN.md 139)。拡張は入れ直した。**全部未コミット**。
- ★ **`quality` の段と、曲線になった `@through` (2026-11-27 の 7 つ目のセッションの後半、DESIGN.md 130.5。未コミット)**: ユーザー: 「これは主にあなたが書くための文法だ。あなたにとって使いやすくなるように直して」。入れた: `quality { through:8 | sharp:4 smooth:4 | }` (語は `@` の名前そのもの、次の語まで続く、語の `@` が勝つ、`steps` には効かない、ポーズと move の中は SH1044)。`@through` は語で向きも続く (腕・頭・足で立つ体の胴)、続けて通る語は平均の速さで。mocap の 22 本は `amc2shosa.py` が `quality { through }` を 1 行書く形で出し直した (1 拍ごとのまま)。測ると 1 拍ごとの譜で腕の加速度が 2〜3 割減、95 % 点は 3〜5 割減。**半拍ごとの譜はまだ 1 拍ごとの 2 倍粗い** (原因は未確認: 体ごとの揺れと見ている)。試験 659 件。**ユーザーの目はまだ**: `out\mocap\shosa\*.shosa` をプレビューで。拡張は入れ直した (サーバー 2026-11-27 21:36。各ウィンドウで Reload Window)。
- ★ **なめらかさを語で: `quality` の段と、曲線になった `@through` を入れた (上の行)。その前に出した設計案 (2026-11-27 の 7 つ目のセッション、DESIGN.md 130.1〜130.4)**: ユーザー: 「譜を直してなめらかにするより、キーワードを書いただけでなめらかな方が便利。検討して。時間はかけない、詳しい人の PR を待つ。そのための文法は要る」。分かったこと: `@through` は速さは保つが語の所で**向きが折れる** (区間ごとに別の弧)。だから前のセッションで効かなかった。見立ての測定 (`out\mocap\interp.py`: 収録の手を 0.25 秒ごとの点にして 3 通りにつなぐ) では、1 本の曲線なら加速度 9.1 (止まる 17.4、いまの `@through` 16.4)、0.5 秒ごとに間引いて止める 7.3 とほぼ同じで、形のずれは 3.9 cm 対 13.3 cm。**案**: (1) `@through` を向きも続く 1 本の曲線に直す、(2) 質の段 `quality { sustained:8 | percussive:4 … }` (全部に `@through` / `@sharp` を書いたのと同じ。語の `@…` が強い。残りの質 swinging・suspended・collapsing・vibratory は PR の入口)、(3) 語を「近くを通る点」にするならしは入れない。決まったら `ChainAt`・`IChain`、語彙表・束縛・文法書、`amc2shosa.py` を `--step 1/2` に戻して 22 本を出し直す。
- **まだ**: 収録を 1 本ずつ見て型 (`shosa:break`・`shosa:ballet`) と 2 本の見本を書き直すこと。数 (腰の高さ・回る速さ・床に着く部位と時刻) を出す道具。Shosa の連続写真と並べて比べること。クラシックバレエの足りない分 (AIST++ の Ballet Jazz: 注釈は CC BY 4.0・SMPL、動画からの姿勢推定) は調べただけ。`floor-lyric.shosa` を消すかはユーザーに聞いている。

## 新しい動作で書いた 4 つのダンスと、それが見つけた骨の反転 (2026-11-27 の 4 つ目・5 つ目のセッション)

ユーザー: 「最近に追加した動作を使って、一連のダンスのシーケンスをいくつか .shosa で書いて」。`samples\dances\` に 4 本 (ずん子、曲なし、どれも `check` は no problems)。**ユーザーの目はまだ**。

- `break-set.shosa` (104、20 小節 46 秒、`shosa:break`): トップロック → ニードロップ → フットワーク → 腕立て → バックスピン → ヘッドスピン → 側転の往復 → 片手フリーズ → 左ひざで客を指す。手は `fist` / `spread` / `point`。
- `ballet-variation.shosa` (108、23 小節 51 秒、`shosa:ballet`): アダージョ (プリエ、ポワント、すね・ひざ・腿を上がって `pointed` で開く `unfold`、`flexed` と `pointed` の `flexPoint`、アラベスク、ピルエット)、アレグロ (シャンジュマン、アントルシャ、ロワイヤル、エシャペ、グリッサード、アッサンブレ、シェネ)、コーダ (ポワント、アティチュード、アラベスク、レヴェランス)。`hands { soft }`。
- `finger-pop.shosa` (120、16 小節 32 秒、`shosa:basics`): 指で数える 1・2・3・パー、シャカ、頭の横のピース、胸のハートと頭上の大きなハート、指差し、指鉄砲、サムズアップ、ロック、最後は開いた指。キャラクターで 6 コマ撮って見た (`out\dances\shots-finger*`)。**書いて分かった**: 手を `head` に置くピースは顔を隠して読めない → `side.fwd(20).up(55).bent(100)` で頭の横、`peace.fingers(up.across(25)).palm(fwd)`。腕を前へ出した指鉄砲は正面から縮んで見えない → 斜め上へ。
- `floor-lyric.shosa` (84、18 小節 51 秒、型なし): 1 つのセクションでゆっくり: ひざ立ち → かかとへ座って床に手 → 片ひざ → 座って脚を上げる → 前屈 → 仰向け → 肩で立って脚を空へ → 開脚 → 座る → ひざ → 立つ。横からの連続写真で見た (`out\dances\lyric.png`)。
- ★ **4 本が見つけた骨の反転とずれ (2026-11-27 の 5 つ目のセッション、DESIGN.md 129)**: 落ちた 13 件は氷山の一角だった (試験は 1 譜の最初の 1 つで止まる。数えると 45 度以上の反転が 150 か所あまり、関節のずれが最大 178 mm)。**直した**: 試験の指の骨の前提、BVH の角度の書き出しの誤り (ジンバルの見分け: 1 コマで 64 度違う骨)、ポワントのつま先、手へ下りる足 (つま先の上を越える)、移り変わりの胴 (`Between` を 1 つの回転に: 側転の下りで肩が外れていた)、倒れた体の頭 (胸から測る)、首の反りの限界 (後ろ 70 度・下 75 度)、手のひらの返し方、足以外のときの足のねじれ。4 本は全試験に入った (`Samples.Names` が `dances/NAME` も返す)。試験 668 件。前からの 189 譜は 1 本だけ変わった (首の限界)。**ユーザーの目はまだ** (連続写真は `out\dances\fix129\`)。
  - **残りの反転 58 か所** (`SkeletonTests.StillFlipping` が数で見張る: ballet-variation 12、break-set 32、finger-pop 13、floor-lyric 2。直したら数を下げる)。一覧は `dotnet run tools\flips.cs -- samples\dances\break-set.shosa`。種類と次の案は DESIGN.md 129 の「残り」: (1) 腰の速い回転 (バックスピン・シェネ: 反転ではない。`turn.left(720):2` が 1 拍で回って見えるのを確かめる)、(2) 脚がまっすぐになる瞬間の腿のねじれ、(3) 速い脚の語の足、(4) 肘が跳ぶ (`bigHeart` の頭上の交差、floor-lyric 989)、(5) `fingers(…)`・`palm(…)` の途中の手。
  - 調べ方: 1 つの骨のコマごとの回りと関節は、スクラッチに書いた小さな `dotnet run FILE.cs` (`#:project ../Shosa.Core/Shosa.Core.csproj`、`tools\flips.cs` が雛形) で出すのが速かった。

## 指・バレエの残り・床の動き (2026-11-27 の 3 つ目のセッション、DESIGN.md 126〜128)

ユーザー: 「バレエの未実装の動作や、指先の動作を指定する動作、ブレイクダンスなどの動作ができるように拡張して」。3 つとも入れた。**ユーザーの目はどれもまだ** (続けて (3) 「身長が違うのでやはり合わない」→ `join.js` の出会う所を、両方の腕が届く一番近い所にした (高い方の手が低い方へ下りる、DESIGN.md 138。手首の間 0.17 → 0.05 m)。(4) 「`clapUp` で手が叩けていない」「`hookB` のひざが短い周期でガクガクする」→ 型 `clapUp` の腕を直し (人形で 12 → 5 cm)、プレビューに自分の両手を合わせる `meetOwnHands` を足した (人形の両手首が近い所ではキャラクターも同じ間隔に)。`hookB` は `bounce:2` (4 拍の型を 2 拍に縮めて倍速) が原因で、拍ごとの `height` に書き直し、`bounce` の注に「縮めない」と書いた (DESIGN.md 139)。拡張は入れ直した。各ウィンドウで Reload Window)。

- **指 (126)**: `hands { fist }`、`rightHand { open.fingers(up).palm(fwd) }`、`fist.index(0)`、`count(3)`。手の語は予約語でない (`move point` はそのまま使える)。手の段を書いた踊りだけ書き出しに指の骨が入る。プレビューは手の段が無ければ relaxed (前は開いた指)。見本 `out\hands\shapes.shosa` (`run-shots.ps1` で 16 の形)。
- **バレエ (127)**: `jump.rightFoot.fwd(0.08m).across(0.13m)` (跳んで五番に閉じる)、`jump.beat` / `jump.change.beat(2)`、`pointed` / `flexed`、`height { pointe }`、`otherShin` / `otherThigh`、`back.floor.bent(40)`、`arms { thigh }` / `{ knee }`。ポーズの足 (`fifth` ↔ `fifth@mirror`) は同じ所で入れ替わる。125.1 の 3 つは済み。見本 `out\ballet\new.shosa`。
- **床 (128)**: `steps { hands.fwd(0.6m) }`・`head`・`back`・`front`・`seat`・`knees`・`leftKnee`・`feet.back(0.6m)`。体ごと倒れる部位では `torso` の向きが全身の向き (`down` が逆立ち)、`facing(…)` で胸の向き。`legs` の段、腕の `side.floor`。`turn` は載っている所で回る。型 `using "shosa:break"` (13 個)。見本 `samples\floor.shosa`、`out\floor\break.shosa`・`lib.shosa`・`cart.shosa`。
- **見てほしい所**: (1) VRM で床の動き (`out\floor\floor-vrm.shosa`): 手が床に付くか、プランクの高さ、髪。(2) 移り変わり (立つ→逆立ち) の自然さ: 力学は無く、2 つの姿勢を混ぜている。(3) 指の形、とくに親指 (`ok`・`pinch` は輪が閉じきらない)。(4) ビートの見え方 (棒人形では分かりにくい)。
- **限界**: DESIGN.md 128 の末尾 (肘で支える形・移動する転がり・めり込み・体格の違い)。文法書の「言えないこと」も直してある。
- **書くときのつまずき (私が何度もやった)**: 語は**その拍に着く**ので、`X:1 down:3` は 1 拍目から下り始める (保つなら `then`)。足以外から `feet` へ戻る拍までに脚の段を `down` にしておく (残っていると SH2004)。`.body` は形の語の最後。
- 試験 C# 623 件、拡張 38 件。既存 189 譜の出力は同じ (`out\pv\corpus-pre126` と `--compare`。型を使う `snag\*` は IR の定義の一覧だけ違う)。次にソルバーを速くする前に `--dump` し直す。

## 振り付けのガイドと Shosa の型 (2026-11-27、DESIGN.md 125、44.2)

- **Copilot が確認なしで書く**: 道具 `shosa_edit` (Lily# の `lilysharp_proposeScore` に倣う。`edits` か `text`、保存、検査を返す)。Add a Dance… で「Run in terminal」の確認が出た件の対策 (44.2)。
- **振り付けのガイド** `shosa guide` / 道具 `shosa_guide` (`docs/CHOREOGRAPHY_FOR_LLM.md`、生成物)、**内蔵の型** `using "shosa:basics|pop|jazz|ballet"` (`Shosa.Core\Library\*.shosa`、106 個)。wab.lys の踊りがワンパターンで遅かった件の対策 (125)。型は 4 つのエージェントが並行して作り、私が合流・試験・見直し。
- **次**: ユーザーが各ウィンドウで Reload Window し、wab.lys で Add a Dance… をやり直して、上手さと速さを見る。その結果でガイドと型を直す。
- **125 節の末尾の引っかかりは確かめ終えた (2026-11-27 の次のセッション、DESIGN.md 125.1)**: `~` の場所の誤り (`wave:4@mirror~`、`fwd~`) は SH1040 が正しく書いた語を言う (前は SH0011 と SH1028 の 2 つ)。SH2003 の 29〜31 m/s は 80 通り試して再現できず。`@through` の SH2017 と、狭い段が move の高さを落とすのは決まりどおりで直さない。**残り (ユーザーが決める)**: バレエの 3 つ (二番から五番へ閉じる跳躍、`fifth` ↔ `fifth@mirror` で前へずれる、シェネの足の開き)。試験 576 件。再現の譜は `out\snag\`。
- CI (`.github/workflows/ci.yml`) と Release (`release.yml`) は GitHub 上で緑 (Node 24 の Actions)。

## 曲から踊りへの導線、第 1 段 (2026-11-26、DESIGN.md 123)

方向 (ROADMAP 2 節の頭): 主な使い方は AI が `.lys` で作詞作曲した曲でキャラクターが歌いながら踊る。導線は 曲 → 歌 → 踊り → 動画 の 4 段で、第 1 段 (この日) が曲から踊りへ。第 2 段 Write a Song over These Chords… と第 3 段 Walkthrough・次の一手の表示は Lily# 側、第 4 段 Arrange an Accompaniment… (Lily#)。3 つの使い方 (AI の曲・既存の曲のコードに新しい歌・既存の曲で踊るだけ) は、どれも最後は「`.lys` に踊りを付ける」に集まるので、第 1 段から作った。

- **`shosa song FILE [--score NAME]`** (`SongReport.cs`) と AI の道具 `shosa_song` (`#shosaSong`、サーバー `shosa/songReport`): セクション (小節・拍・秒、繰り返しは `Chorus, verse 2`)、歌うパート、歌詞を小節ごとに `bar 2 (beat 20)  zunda+metan: 1い 1.5は … 3.5よ~1.5`。
- 文法書「Dancing to a song」に **「Choreographing the words」** (GrammarDoc.cs)。`check` が `X sings N syllables, from beat A to B` を言う。
- **Add a Dance…** (`.lys` の右クリック、`addDance.ts`・`danceText.ts`): score・歌うパートごとのキャラクター・どんな踊りかを聞き、`SONG.shosa` の骨組み (music・dancer … sings・score) を書いてプレビューを開き、Copilot のチャットに振り付けを頼む。曲のフォルダーがワークスペースの外なら先に足す・開く (チャットが編集ごとに止まるのを避ける、`92190b3`)。**ユーザーが実際の VS Code で通した**: Orecchiante の `We're An American Band.lys` に zunko で、チャットが 13 セクション全部を書き `check` は no problems。
- 書き手の試験 (123.4): サブエージェントが文法書と `shosa song` だけで Spring Breeze Bicycle に振りを付け、言葉に置いた 8 か所はみな狙った拍。指摘 5 つを直し、続けて 6 つ目 (move の中の語の誤りが使った所ごとに出る) も直した (123.5: その語に 1 回、`at beats 2, 6 and 10`。`InMoves.cs`)。残りの指摘は 123.4 の「まだ」。踊りは `out\choreo\bicycle.shosa` (曲 `out\choreo\bicycle.lys` は Lily# の site の写し): ユーザーの目で見る候補。
- 試験 C# 567 件、拡張 32 件。**`tools\test-extension-host.ps1` は変更前から動かない** (31 秒で報告なし、VS Code 1.147.0): 調べていない。
- この日、ほかのリポジトリにも手を入れた (コミット済み、push はユーザー): Lily# の New File を 1 項目に (`Lily# Score (.lys)…` → Blank / Compose with AI… / Recording / Scan / MusicXML)、Compose with Copilot… → Compose with AI… (`fbaf1ff63`)、Sound Font (`f5bebb00f`、出すには版を 1.0.1 に) と Cantoria (`85020cb`) に `extensionDependencies: yotsuda.lilysharp`。
- **第 2 段 Write a Song over These Chords… は Lily# に入れた (2026-11-26、コミット済み・push はユーザー)**: ユーザーの決定どおり **同じ `.lys` に歌のパートを足す**、伴奏は元の録音。`.lys` の右クリック → 1 行の質問 → Copilot のチャットが Lily# の `readGuide` (topic `song`) を読み、`writePart` 1 回で `part vocal { instrument alto  lyrics words }`・`singer female sings on vocal`・セクションごとの旋律と歌詞を書く (譜表の一番上)。設計は Lily# の `docs/song-over-chords-design.md`。**実物のチャットは誰も通していない**: ユーザーが `We're An American Band.lys` で試し、その後 Add a Dance… で歌に合わせた振りになるかを見る。
- **第 3 段 (Walkthrough・次の一手の表示) は Lily# に入れた (2026-11-26、ユーザーの指示「第 3 段を着手」、Lily# `491567514`、コミット済み・push はユーザー)**: 設計は Lily# の `docs/song-to-dance-design.md`。Lily# のパレット **Lily#: From a Song to a Dance (Steps)** で 4 段のウォークスルー (歌を書く → 声で歌う → Shosa の Add a Dance… → Shosa の Export MP4 Video…)。チャットの提案の Accept で曲に初めて `singer` の行が入ると、右下に「次は踊り」と **Add a Dance…** (Shosa が無ければ Install Shosa)。Lily# は `shosa.addDance` に曲の Uri を渡す (Shosa 側は変えていない)。**Shosa が Marketplace に出るまで、Install Shosa は拡張の検索で止まる。** ユーザーの実機はまだ。
- **第 4 段 Arrange an Accompaniment… は Lily# に入れた (2026-11-26、Lily# `6895373bd`、コミット済み・push はユーザー)**: 設計は Lily# の `docs/accompaniment-design.md`。ユーザーの決定どおり、チャットがコード譜から伴奏 (既定はピアノ・ベース・ドラム、曲に既にあるパートは残す) を書く。Accept すると録音は外さず「音だけ」切る: 隣の `.orecchiante.json` に `"silent": true`、小節は時計のまま。Lily# のミキサーで戻せる。Lily# の stems は録音の行を出さない (`timeline` は `recording` のまま)。ユーザーの実機はまだ。
- **Shosa 側の `"silent": true` は入れた (2026-11-26、DESIGN.md 124、ユーザーの指示「第 4 段を着手」)**: 拍は録音の小節のまま、プレビューの音・時計・MP4 と音の書き出しは録音を使わない (stems、なければ曲の音符)。黙った録音は音のファイルが無くてもよい。`shosa song` と Sound の題・ミキサーの注が「黙っている」と言う。試験 568 件・拡張 32 件。**鳴らして確かめてはいない** (ハーネスも実機も): ユーザーの実機で、伴奏を Accept した曲に Add a Dance… → 伴奏の stems が鳴り録音が鳴らない・MP4 に録音が入らない。拡張は入れ直していない。報告は `docs\repro\lilysharp-report-2026-11-26-silent-recording.md`。
- **Orecchiante への依頼 1** (`docs\repro\ORECCHIANTE-REQUESTS.md`、オーナーの依頼 2026-11-26): 録音の歌のメロディ (と歌詞) を `.lys` に。Add a Dance… を `We're An American Band.lys` に使った振付が退屈だった (歌がなく手がかりがセクション名だけ) ため。`fixed` になったらその曲で `shosa song` と Add a Dance… を確かめて `done`。Orecchiante の HANDOFF の頭に「見る」の 1 行を足した。

## 最初のリリース 0.3.0 の準備 (2026-11-25 の 7 つ目のセッション)

ユーザー: 「最初のリリースの準備をして。GitHub の README に動画をのせたい。ふさわしい .shosa を書いて。私が VS Code で確認して動画にする」。

- **動画の譜 `samples\hello.shosa`**: 最初は曲なしの 8 小節のループを書いたが、ユーザー: 「Shosa の大きな特徴は音楽に合わせて figure を動かせるところだから、音楽があった方が良い」→ **ずんだもんとめたんの自己紹介の 30 秒の切り出し** (`form { Intro Chorus Coda }`、16 小節)。曲は Lily# の `site\songs\` の写しを `samples\Zunda-to-Metan-no-Jikoshokai.lys` に。振りは `scratch\` の試作のサビを英語の名前とコメントに直したもの (1 小節 1 語の `move`、セクションは `body` の段)。`check` は no problems、連続写真で見た。**ユーザーの目と録画はこれから**。
  - **歌声** (ユーザー: 「歌声シンセを入れて」): 曲には NEUTRINO の `singer` が 2 行あるが、踊りが自分の `form` を持つと拡張は歌声 (Lily# の stems) を使わない (`stems.ts`: 曲の順のままのときだけ)。そこで **曲の方を切った**: `samples\hello.lys` (写しの `form` を `Intro Chorus Coda` に)。`hello.shosa` は `form` を書かない。この PC の Lily# は 0.17.1 (フォルダー名は 0.16.0 のまま)。
  - **モデル** (ユーザー: 「規約を確認して、ずんだもんのモデルを。めたんは無償モデルがないので zunko で」): `dancer zundamon humanoid "models/zundamon.vrm"`、`dancer zunko humanoid "models/zunko.vrm" sings metan`。ファイルは `samples\models\` に置いたが **git には入れない** (`.gitignore` に `samples/models/*.vrm`、37 MB)。`samples\models\README.md` に出所と規約の要点。規約 (人型 2025 ver.A1 と ずん子 2023K の `*vn3license*` を全文読んだ、どちらも ver.2023.1 で同じ): 個人・法人とも非営利に限り可、映像作品・配信 (YouTube 含む) 可、未改変の再配布は無償に限り可、調整と形式の変換は可、改変は要問い合わせ、ソフトウェアへ組み込んで取り出せない形で配るのは要問い合わせ、性的・暴力・政治宗教は不可、クレジット不要。README の動画は「映像作品・配信」に当たり、Shosa は無償なので範囲内と読んだ。README にクレジットを 1 行足した。**読んでいないもの**: zunko.jp のキャラクターのガイドライン (ずん子をめたんの役に使うこと) と NEUTRINO の歌声ライブラリの規約 (クレジットの要否)。窓なしの Chrome で 2 体が踊るのは見た (`out\hello\shots\`)。
- **2 本目の動画の譜 `samples\juggle.shosa`** (ユーザー: 「ジャグリングの動作も紹介したい。hello の後ろに 1 人足すか、別の動画か」→ 別の動画を勧めて書いた): ずん子 1 人。最初は 11 小節 24 秒だったが、ユーザー: 「もっと複雑なルーティンとサイトスワップをばりばり入れて」→ **25 小節 52 秒、テンポ 116** (`@clawCatch` が 113 以上を要る。テイクアウトをユーザーが合わせたのは 110: 116 での見え方はユーザーの目で)。3 → リバース → 531 → 441 → (4) 51 → (2) 52512 → 55500 → (4) 7131 → (2) 4413 → 5241 → 45141 → テニス → ハーフシャワー → ミルズ → ウインドミル → テイクアウト → クロー → 同期の (4,2x)* → 止めてお辞儀。つなぎの投げ (かっこの中) は `check` の SH2019 が言ったとおり。球は 3 個のまま (1 つの段で個数は変えられない)。`check` は no problems、窓なしの Chrome で 4 コマ見た (全部の技は見ていない)。**見つけたこと (未修正)**: `3:4@halfShower` からすぐ `3:4@mills` へ続けると、書き出しの右手の骨が 1 コマで 54 度回る (`No_bone_flips` が落ちた、テンポ 116 の 802 コマ目)。譜では間に素のカスケードを 1 拍入れて避けた (`3:3@halfShower 3:1`)。README に 2 本目の置き場所のコメント。**ユーザーの目と録画はこれから**。
  - **4 人にした** (2026-11-25 の 8 つ目のセッション。ユーザー: 「ちょっとさびしいので、5 個ボール、クラブ、リングをまわす 3 人を追加。リングは少し遠めで 7 つ、クラブは 3 つでサイトスワップをばりばり」): 中央のずん子と左のずんだもん。最初はずん子が 3 個・左が 5 個だったが、ユーザー: 「中央のずん子が 5 個、ずんだもんは 3 個」→ 役を入れ替えた (役 `five` = ずん子、`every 1/3`: 645・744・75751・753・663・97531・7733・66661。役 `three` = `zundamon`、元の 3 個の譜のまま)、右に `clubber` (最初はクラブ 3 本を `every 3/4` で書いたが、ユーザー: 「クラブは 5 本回して」→ **5 本、`every 1/2`**: クラブは 0.45 m より低いとぶつかるので 4 以上の数だけ。5・645・744・7445・6455・64645)、後ろ 2.2 m に `ringer` (リング 7 枚、`every 1/3`。ユーザー: 「投げ方も少し変化を」→ 6 以上の数だけで 867・966・9667・8677・86867・96686、`7:4@halfShower` 2 小節と `7:4@reverse` 1 小節。リングの技は `check` が通り、止め絵でハーフシャワーの手が左右に開くのは見たが、動きは見ていない。立ち位置はユーザーの指示で `at 0.5 -2.2`: 正面からはずん子の袖に少し隠れる)。4 人とも 25 小節目でお辞儀。モデルは `../out/vrm/` (ユーザーが直して zunko・zundamon・sample・sample)。`check` は no problems (100 拍、51.72 秒)、窓なしの Chrome で 4 コマ見た (`out\pv\shots-four\`: 4 人が立って回している所まで。動きは見ていない)。**ユーザーの目と録画し直しはこれから**。コミットしていない。
  - **無料のモデル** (同じセッション。ユーザーが VRoid Hub の「歴代サンプルモデル」(登録者 Coatie、<https://hub.vroid.com/characters/4593660874193246717>) を見つけた): Vita のページを Chrome で読んだ: 説明に「全て CC0」、利用条件は商用・再配布・改変すべて OK、クレジット不要、VRM 1.0。同じキャラクターに Sendagaya_Shino・Sendagaya_Shibu・Darkness_Shibu・Vivi・Victoria_Rubin (それぞれのページは開いていない)。ユーザーが落としたのは **千駄ヶ谷 篠の `.vrm`** (`Downloads\3Dmodel\7989649190987387872.vrm`。ファイルの中の条件も全部可) → `out\vrm\shino.vrm` と `samples\models\shino.vrm` に写し、`clubber` に着せた (止め絵で見た)。ほかの 2 つの zip (ダークネス渋・千駄ヶ谷渋) は中身が `.vroid` (VRoid Studio の編集ファイル) で、そのままでは使えない: VRoid Studio で VRM に書き出すか、VRoid Hub から `.vrm` を落とす。`sample.vrm` の正体はファイルの中を読んで分かった: pixiv の `VRM1_Constraint_Twist_Sample` (© 2022 pixiv Inc.、商用・再配布・改変可、クレジット不要)。`samples\models\README.md` に 2 体の出所を足した (sample の配布元の URL は記憶から書いた: 未確認)。**未コミット** (`juggle.shosa`、`samples\models\README.md`)。README の録画は `clubber` が sample のときのもの。
  - **見つけたこと (未修正、譜で避けた)**: 5 個・クラブ 5 本・リング 7 枚の 3 人が `5:2 skip:2` (`7:2 skip:2`) で 98 拍目に止めると、お辞儀へ傾く胴 (`up:2 up.fwd(30):1`) と重なって、止まる直前 (97.5〜97.8 拍、1513〜1518 コマ目) に上腕が 1 コマで 48〜50 度回り、`No_bone_flips("juggle")` が落ちた (4 人にしたコミット `492175f` から。その時は全試験を走らせていなかった)。胴の段を外すと通る。3 個 (`3:2 skip:2`) は同じ書き方で通る。→ いったん 3 人を 1 拍早く止めて避け (`d403189`)、続けて **ソルバーを直した (DESIGN.md 118.50)**: 原因は、手の輪の中心が骨盤の前に固定で、傾いた肩が手の上へ来て手が肩から 0.17 m を通ること。両肩が骨盤より前へ出たぶん、輪の中心を前へ (`JuggleLeanFree`)。64 譜の `--compare` で変わったのは傾きながらジャグリングする 4 譜だけ。譜の最後は `5:2 skip:2` に戻した (README の録画と同じ譜)。試験 558 件。再現 `out\juggle\stopbow.shosa`、測る `out\juggle\stopbow.py`、控え `out\pv\corpus-lean` (この直しの前)。試験の文言に踊り手の名前を足した (`SkeletonTests.cs`)。**ユーザーの目はまだ** (最後のお辞儀で手が前へ出る)。続けて (3) 「身長が違うのでやはり合わない」→ `join.js` の出会う所を、両方の腕が届く一番近い所にした (高い方の手が低い方へ下りる、DESIGN.md 138。手首の間 0.17 → 0.05 m)。(4) 「`clapUp` で手が叩けていない」「`hookB` のひざが短い周期でガクガクする」→ 型 `clapUp` の腕を直し (人形で 12 → 5 cm)、プレビューに自分の両手を合わせる `meetOwnHands` を足した (人形の両手首が近い所ではキャラクターも同じ間隔に)。`hookB` は `bounce:2` (4 拍の型を 2 拍に縮めて倍速) が原因で、拍ごとの `height` に書き直し、`bounce` の注に「縮めない」と書いた (DESIGN.md 139)。拡張は入れ直した。
- **プレビューにキャラクターが残る件** (ユーザー: 「juggle.shosa から hello.shosa にタブを切り替えたら、ジャグラーの figure が残った」): `characters.js` の `dress` が、踊り手の数が減ったとき (2 人の譜 → 1 人の譜) に余った分を片付けていなかった (最初の VRM のコミットから。コメントだけあって中身が無かった)。残った 1 体は場面に立ったままになり、次に 2 人の譜へ戻ると 3 体見える。→ 余りを `undress`。窓なしのページでは再現を撮っていない (ハーネスは 1 クリップだけ): **ユーザーの目で確かめる**。
- **README の動画** (ユーザー: 「そのふたつを README にのせて」): ユーザーが書き出した `samples\hello.mp4` (32 MB)・`juggle.mp4` (50 MB、どちらも 1920×1080、git には入れない: `.gitignore`) を ffmpeg で 1280×720・CRF 26 に縮めて `docs\media\hello.mp4` (3.4 MB)・`juggle.mp4` (3.0 MB)、止め絵 `hello.jpg`・`juggle.jpg`。README の冒頭は止め絵 2 枚の表で、押すと mp4 のページへ行く。**ページの中で再生するプレーヤーにするには、GitHub の編集画面へ mp4 を落とす必要がある** (GitHub が自分の置き場の URL にだけプレーヤーを出す、という理解。ここでは確かめていない): README のコメントに書いた。
  - **その後** (同日): ユーザーが GitHub に 2 本を上げ、その URL (`github.com/user-attachments/assets/…`) を README の冒頭に置いた (見出し 1 行 + URL だけの行、の 2 組。URL は行に単独で置かないとプレーヤーにならない、という理解)。止め絵の表はやめた。`docs\media\` の mp4 と jpg は README からは使われなくなったが、残してある (消すかはユーザー次第)。
- **モデルのパスの探し方** (ユーザー: 「Ctrl+Shift+Up/Down で出てくるモデルは、設定のフォルダーからの相対パスであるべき」。DESIGN.md 114 の末尾): dancer の行のファイルは **`.shosa` のフォルダーから、なければ `shosa.models.folder` から** 探す (`models.ts` の `resolveModel`)。キーは設定のフォルダーからの短い名前で書く。言語サーバーは変えていない (文法書の 1 行だけ)。ホストの試験は通った (キーの書く形 3 つ)。**試験していない**: プレビューが短い名前のモデルを実際に着せること (`extension.ts` の `post`。型検査だけ) → ユーザーの目で。設定を替えた瞬間には引き直さない。`samples\juggle.shosa` の作業ツリーにはユーザーの `"../out/vrm/sample.vrm"` が未コミットで残っている (触っていない)。
- **文書**: CHANGELOG 0.3.0 に日付 (2026-11-25。出す日が変われば直す)、ジャグリング・歌う口とマイクを足した。拡張の README にも。根の README は Status を「0.3.0 が最初のリリース」にし、冒頭に動画を置く場所のコメント (`<!-- VIDEO: … -->`)、`samples/hello.shosa` への案内。FOR_AGENTS の「まだ公開していない」を直した。
- **README を書き直した** (2026-11-26、ユーザー: 「readme をあるべき形に」): 先頭の売りを「テキスト (または AI) で書き、キャラクターが曲に合わせて踊り・歌い・ジャグリングする。動画にも、ゲームエンジンへの書き出しにも」に。用途の順は 動画 → AI が書ける → ゲーム (固有の動きに限る、定番の歩きは素材集で) → 記譜法。例は wave をやめ hello と juggle の抜粋。「モーションキャプチャーほど自然ではない」と正直に書いた。節は Trying it (hello・モデル・juggle・AI に書かせる) を足し、拡張の節は短く。拡張の README は冒頭の 1 文だけ同じ向きに。Trying it に「自分の録音 (MP3) で踊る」= Orecchiante で `.lys` (小節線・コード・セクション、音符なし) を作り `music` で参照、を足した (ユーザー: 「それはすでにできる」。前は README に道が無かった)。**出す前に `tools\pack-extension.ps1` をもう一度**。
- **確かめた**: `dotnet test` 543 件、`npm test` 28 件、`tools\pack-extension.ps1` → `artifacts\extension\shosa-win32-x64-0.3.0.vsix` (36 MB)、それをこの PC に入れた (`deploy-extension.ps1 -NoPack`)。
- **2026-11-27 に出す準備を済ませた** (ユーザー: 「リリースの準備を進めて」): 表示名は **Shosa 3D Choreographer** (ユーザーの選択、`379fdf5`)。CHANGELOG の Unreleased を 0.3.0 (日付 2026-11-27、出す日が変われば直す) に入れ、初版に「前は」を書かない形に。歌詞に関わるもの (口・`shosa song` の歌詞・Add a Dance… の言葉への振り) と黙った録音は **Lily# 0.18.0 以上が要る** と CHANGELOG と拡張の README に書いた: 公開中の Lily# 0.17.1 には `lysc timeline` の `sung` (依頼 6、`4af9ee58a`) が無い。**出す順は Lily# 0.18.0 → Shosa 0.3.0 (→ Orecchiante 0.18.0、Lily# の次を待っている)**。`shosa song` の英語の歌詞の引用に空白 (`"Last night in Lit tle‿Rock"`: `sung` は Lily# のハイフンを落とすので単語の中も分かれる → Lily# への依頼 8 が `aeed53aa3` で 4 つ目の要素 `true` を足し、Shosa が読む: Lily# 0.18.0 で `"Little‿Rock"`、Shosa は done)。再生中に位置のスライダーを動かしても止まらない (`57aa51b`)。ユーザーの試験の結果はまだ (手順は会話で渡した。写しは `scratch\usertest\`)。Lily# への依頼 7 (フォントを替えると Lily# のプレビューの声が消える) は Lily# が `fixed 5708accf3`: エンジンのある所で確かめるのは Shosa 側。
- **残り (ユーザーの手)**: (1) 済み (README の動画は上げてある)。(2) Lily# 0.18.0 を出してから push。(3) **タグを push すると出る** (2026-11-27、ユーザー: 「タグをプッシュしたらリリースされるようにして」): `.github\workflows\release.yml` (Calamo・Orecchiante のものに倣った) が、版と CHANGELOG の頭の節を確かめ、PAT を確かめ、`dotnet test`・`npm test`、`tools\pack-extension.ps1`、GitHub のリリース (本文は CHANGELOG の頭の節、.vsix を添付)、Marketplace (`tools\publish-marketplace.ps1`、載るまで待つ)。**最初のタグの前の準備は済み** (2026-11-27): 秘密 `VSCE_PAT` (Lily#・Calamo と同じトークン) を足した。Release を手で走らせ、試験と pack が緑 (run 45951363906、.vsix 約 38 MB)。ランナーには Lily# の拡張がないので、両ワークフローとも Lily# の最新リリースの `lysc` を `SHOSA_LYSC` で渡す。`.gitattributes` で LF に固定 (ランナーの autocrlf で CRLF になり、補完のテストが落ちた)。push と PR では `ci.yml` が走る。(4) `git tag v0.3.0` → `git push origin v0.3.0`。README や CHANGELOG を直したら、出す前に `tools\pack-extension.ps1` をもう一度 (パッケージに入る)。

## 体の場所に置く手を、キャラクター自身の体へ (2026-11-25 の 7 つ目のセッション、DESIGN.md 122)

ユーザー: `hello.shosa` で「めたんの手が頭にめり込んでいる」→「自動で補正する機能があると良いかな」→ 方針を答えて「着手して」。

- **入れた**: 頭の場所の語 (`head` `chin` `forehead`) の手を、プレビューがキャラクター自身の頭 (メッシュから測ったあご・額・頭の横) へ寄せる。クリップに `touch` (手・場所・コマごとの重み、`Solver.Touches`)、プレビューは `preview\touch.js`。向きの語の手は動かさない (方針)。書き出しは変わらない。
- **確かめた**: ずん子・ずんだもん・ミニで補正なし/ありを撮って比べた (`out\touch\`、122.2)。`hello.shosa` の `listen` は `head` に戻した。試験 547 件と 28 件。続けて (3) 「身長が違うのでやはり合わない」→ `join.js` の出会う所を、両方の腕が届く一番近い所にした (高い方の手が低い方へ下りる、DESIGN.md 138。手首の間 0.17 → 0.05 m)。(4) 「`clapUp` で手が叩けていない」「`hookB` のひざが短い周期でガクガクする」→ 型 `clapUp` の腕を直し (人形で 12 → 5 cm)、プレビューに自分の両手を合わせる `meetOwnHands` を足した (人形の両手首が近い所ではキャラクターも同じ間隔に)。`hookB` は `bounce:2` (4 拍の型を 2 拍に縮めて倍速) が原因で、拍ごとの `height` に書き直し、`bounce` の注に「縮めない」と書いた (DESIGN.md 139)。拡張は入れ直した。
- **ユーザーの目はまだ**。**残り**: 胴の場所 (`chest` `hip` `belly` `shoulder`、`clap`)、向きの語で埋まった手を知らせること (122.2 の「まだ」)。
- `out\pv\corpus` の `juggle.takeouts`・`takeouts-test` の控えは 13:38 のテイクアウトの変更より前のもの: 次にソルバーを速くする前に `--dump` し直す。

## 座る: `height { sit(0.45m) }` (2026-11-25 の 5 つ目のセッション、DESIGN.md 121、Hanamichi の依頼 1)

- **語**: 高さの段の `sit(0.45m)` (かっこは床から座面まで。`sit` だけなら 0.45 m。0.1〜0.8 m)。ほかの高さ (`mid` など) で立つ。移りは高さの決まりどおり前の語の時間: `mid:2 then:2 sit(0.45m):4 then:4 then:2 mid`。
- **ソルバー** (`Solver.cs` の `SitAt`・`Core`・`TrunkAt`、`Rig.SeatHip`・`Rig.SeatBack`): 足はそのまま、腰が座面の 0.09 m 上・かかとの後ろ 0.45 m (椅子) へまっすぐ。途中は胴が前へ 28° まで傾く (`torso` の段の上に足す)。座っている間は体重の揺れを止め、書いていない腕と `down` は手を腿に置く (`ArmOf.Rest`)。座っている間・移りの間に足が動くと SH2024 (踊り手ごとに最初の 1 語)。
- **確かめた**: 連続写真 (`out\sit\`)、clip の数、2 人で違う座面、ずん子 (`out\sit\vrm.shosa` を `run-shots.ps1`)。試験 `SitTests` 8 件、全部で 530 件。前からの 60 譜は数も IR も同じ。見本 `samples\sit.shosa`。
- **ユーザーの目はまだ**。拡張は入れ直した (各ウィンドウで Reload Window して `samples\sit.shosa` をプレビュー)。
- 入れていない: 背もたれ・ひじ掛け、脚を組む、足が浮く高い椅子、床に座る。向き合って座る 2 人が同時に立つと、前かがみの頭が近づく (0.6 m 離れで重なりかけた。SH2007 は出なかった): Hanamichi の見本で気になれば、立つ時刻をずらすか `SitLean` を見直す。
- **曲がった道 (依頼 2)**: `leftFoot.fwd@turn(left(15))` の歩を続けると弧 (121.3)。文法書の「言えないこと」から外し「The feet」に書き方を足した。行き先を言う語 (「b の前まで歩く」) は Hanamichi の答え待ち。

## 編集のたびに固まらないように (2026-11-25、DESIGN.md 120)

ユーザー: 「.shosa を編集するとプレビューが更新されるまで少し固まる。Roslyn の red-green tree を参考にインクリメンタルビルドを」。測ると、固まりはプレビューのページ (編集 1 回 3.3 秒: 全コマ・全員ぶんの腕のめり込みよけのやり直し) だった。

- **プレビュー**: 変わったコマだけ腕を出し直す (`characters.js` `movedFrames`、`clearance.js` `elbowSwings(…, was, dirty)`)。3320 → 16 ms、全部やり直しも 3300 → 320 ms。結果は前と完全に同じ (照合済み)。
- **サーバー → 拡張 → ページ**: 最初だけ全部、あとは変わった行だけのパッチ (`Shosa.Lsp\ClipPatch.cs`、`preview\patch.js`、拡張が `clipPatches: true` と言う)。13 MB → 113 KB。パッチは前のものを書き換えず、変わらなかった物は同じオブジェクトのまま (下流はそれで使い回す)。
- **打っている間は解かない**: 並んだ編集は最後の本文で 1 回だけ解く (`Program.cs` の読むスレッド、`LanguageServer.Flush`)。
- **ソルバー**: コマごとの体幹を覚える (`SolvedAt`、`CoreOf`)。105 → 約 70 ms、出力は全部同じ。サーバーの編集 1 回は 210 → 約 90 ms。
- **決まり (120.6)**: ソルバーを速くする変更は `tools\perf --dump` / `--compare` で全部の数が同じことを確かめる (60 譜の控えは `out\pv\corpus`、作り直しは 120.6 の一覧)。「ほぼ同じ時刻」の使い回しは数が変わるので退けた (最大 4.5 mm)。
- 測る道具: `tools\perf` (サーバー、段ごと)、`out\pv\run-perf.ps1` [-Messages] (ページ、窓なしの Chrome)。
- **続き (2026-11-25 の 2 つ目のセッション、DESIGN.md 120.8〜120.11)**:
  - **語の場所だけが動いたクリップは解かない** (120.8): `ShosaCompilation.Compile(…, previous)`、`Shosa.Core\SolvedClip.cs`、`Solver.Moved`。コメント・空行・踊らないセクションの編集は 85 → 約 13 ms。figure は同じオブジェクトのまま、ソルバーの診断は語の新しい場所へ。
  - **ジャグリングの手の場所を時刻で引く** (120.9): `takeouts.shosa` のソルバーが編集 1 回 373 ms かかっていた (手のキーを頭から探すのが 1 コマ 1 万回) → 25 ms。`Juggling.Planned`。出力は全部同じ。**固まりを調べるときは、ユーザーがいま触っている譜でも測る**。
  - **長いクリップは並列に解く** (120.10): `Solver.PosedAhead`、`Solver.FramesAtOnce` (環境変数 `SHOSA_FRAMES_AT_ONCE` は `tools\perf` 用)。出力はどう切っても同じ (試験 `FramesAtOnceTests`)。静かな窓で測って上限を 6 本に決めた (ずんだもんとめたんの編集 1 回 73 → 56 ms。4〜6 本が一番速く、増やすと GC 待ちで遅くなる)。
  - **ソルバーの割り当てを減らした** (120.12): 段の読み取りを構造体に (`IChain<T>`、`ArmOf`・`LegShapeOf`・`GazeOf`…)。1 回解くのに 60 → 17 MB、ソルバー 1 本 68 → 47 ms、6 本 40 → 25 ms、編集 1 回 57 → 約 50 ms。型ごとの割り当ては `tools\perf --allocations FILE.shosa`。残りの半分はソルバーの外 (束縛、パッチと JSON)。
  - **束縛の割り当てを減らした** (120.13): 構文木の子の配列をノードごとに 1 回だけ作る (`SyntaxNode.ChildNodes` `ChildTokens`)、語の `Seg` の余分な写しをやめる。18.8 → 9 MB、束縛 15.7 → 6.4 ms、編集 1 回 51 → 43 ms。`tools\perf --allocations FILE.shosa --binder`、`--bind`。残りの根はセクションを何度も束縛すること (差分にするには設計が要る)。
  - **束縛のどこが重いかを調べて直した** (120.14、2026-11-25 の 3 つ目のセッション): 束縛の 45% は「セクションの長さを知るためだけの歩き」だった → 長さだけの歩き (`_mute > 0`) では語の中身を作らない。語の意味は語のノード・チャンネル・鏡写し・踊り手ごとに 1 回だけ求めて写しを渡す (`Meant`)。`Resolve` の勝者探しを掃き出しに。`q` の指す `{ }` を覚える。歩く仕組みの割り当てを減らす。束縛 2.78 → **1.10 ms**、8.7 → 3.1 MB、編集 1 回 41.7 → 36.9 ms、動きの変わらない編集 10.6 → **3.8 ms**。出力は 60 譜と壊した 503 譜で IR まで同じ。**束縛はもう固まりの原因ではない** (残り 1 ms。差分にしても得るのは最大それだけ)。
  - ★ **速さは温めてから測る** (120.14): 300 回の平均は JIT の温まり途中で、本当の数の 2〜3 倍だった (120.13 の「束縛 6.4 ms」は 2.8 ms)。`tools\perf` は 2〜3 秒温めてから測る (`--cold` で温めない)。プロファイル (`dotnet-trace`) は安全点でしか取れず割り当てる所に偏る: 木は使えるが、関数の中は `Stopwatch` を仮に入れて測る。
  - **束縛を速くする変更の確かめ方** (120.14): `--dump`/`--compare` が束縛の出力 (IR 全部) も `NAME.ir.json` に控えて比べる。加えて `python tools\perf\mutate.py FOLDER` で壊した譜を作り (samples などの写しの中に)、直す前の束縛で `--dump`、後で `--compare` (40 譜ずつ渡す)。
  - ★ **速さを測る前に、ユーザーに静かな窓を頼み、静かだと確かめてから始める** (ユーザー、2026-11-25)。出力の照合 (`--compare`) や試験には要らない。
  - **プレビュー: ジャグリングの figure も変わったコマだけ** (120.15、4 つ目のセッション): 全コマやり直しで 3 人 44 秒の `out\juggle\demo.shosa` は編集 1 回 約 450 ms かかっていた → 28 ms (テイクアウトは 65〜100 → 9〜18 ms)。`characters.js` の `movedFrames`・`juggledOtherwise`・`handsOf` (手に言うことは figure ごとに 1 回)・`millsOf`・`swingsOf` の `moved`・`trackPalms(…, was, moved)`。全部やり直した結果と数が完全に同じ (`out\pv\harness-perf.html` が手のひら・前腕・腰・肘の角度も比べる)。
  - **長さが変わる編集もパッチで** (120.16): 末尾に小節を足す・削る編集 (曲に合わせない譜ではいちばん多い) は、クリップ丸ごと送り直し・全コマやり直しだった → パッチに `counts` を足し、ページは前に無かったコマだけ「変わった」とする。テイクアウトの末尾に 2 秒足して 約 100 → 14〜20 ms。試験 `ClipPatchTests`・`patch.test.mjs`。
  - ★ 120.15・120.16 の数は **静かな窓の外** (CPU 13〜32%) で測った。差が大きいので結論は変わらない見込みだが、数を引くときは測り直す。
- **ユーザーが見るのはこれから**。120.16 まで拡張に入れ直した (2026-11-25 10:33 のサーバー。各ウィンドウで Reload Window)。残り: (1) 開いたとき・テンポを変えたとき・キャラクターを替えたときのページの全コマ (ずんだもんとめたん 320 ms、demo 約 450 ms)。(2) サーバーの編集 1 回 約 37 ms の大半はソルバー (6 本で約 28 ms: `Chain` が段の頭から語を探す所が候補。静かな窓でプロファイルしてから)。(3) `juggle` はパッチでも丸ごと送る (160〜260 KB、読むのは 1〜2 ms)。束縛の差分はもう要らない (120.14)。ソルバーを時間の窓で差分にするのは、いまの作りでは正しさの根拠が取れないのでしていない。
- Hanamichi の依頼 1・2 は 5 つ目のセッションで答えた (上の「座る」)。

## 現在地 (2026-11-22 の終わり)

**試しの 1 曲を AI だけで振り付けた**: `scratch\Zunda-to-Metan-no-Jikoshokai.shosa` (曲は隣の `.lys`。`scratch\` は git に入っていない)。ずんだもんとめたんの 2 人、58 小節 108.75 秒、`check` は no problems。
歌う方が前に出て身ぶり・聞く方は揺れて相手を見る、サビは鏡写しのユニゾン (手拍子、指差し、お辞儀、「なのだ」「ですわ」の決め)、Bridge で向き合って右手をつなぐ、Coda で回って決めポーズ。
ユーザーの評: 「最初のバージョンとしては出色」「あとは背景とカメラワーク」。ただし「まだ生身の人間の動きには見えない、この方法で高度なダンスまでは難しい気がする」。

- **書いて分かった言語の穴**: 指 (ピース、ハート)、横並びで内側の手をつなぐ (同じ側の手どうししか合わせられない)、曲線に沿う歩き。定番の振り (ステップ・タッチ、お辞儀、指差し) を全部部品から定義した (語彙集があれば名前で済む)。誤りは語の順 (`X@sharp:N` → `X:N@sharp`)、大きな腕の `@sharp` が速すぎる (SH2003)、跳躍が高すぎる (SH2016) の 3 種。
- **VRM**: ユーザーが公式の無料モデルを落とした。`out\vrm\mini-zundamon.vrm`、`out\vrm\mini-zunko.vrm` (VRM 1.0 版の写し。元の zip の中身は `out\vrm\mini-zundamon\`、`out\vrm\mini-zunko\`)。口の形の名前は sample.vrm と同じ。ミニめたんは無いので **めたんの役は仮にミニずん子**。等身のめたんは公式で 3,300 円 (BOOTH、未購入)。
- **モデルの規約 (zip の `*_使用ライセンスvn3.pdf`)**: 個人は **非営利目的に限り**、YouTube への使用は許可、性的・暴力・政治宗教は不可、改変は要問い合わせ、クレジット不要。「営利」は「商用目的または対価を受け取るための行為」。zunko.jp のガイドラインは「YouTube の広告・スパチャ程度は非商用」と書くが、モデルの規約は別の文書なので、**収益化するなら SSS LLC. に問い合わせ** とユーザーに伝えた。
- **ほかのモデル (2026-11-22、ユーザーが `C:\Users\ytsud\Downloads\3Dmodel` に集めた)**: VRM 1.0 版を `out\vrm\` に写した: `zundamon.vrm` (ずんだもん人型 2025 ver.A1、頭 1.11 m の子どもの背丈)、`zunko.vrm` (東北ずん子 2023K、頭 1.35 m)、`zundamon-normal-walking.vrm` と `zundamon-normal-flying.vrm` (ずんだもんの通常の姿 = 餅のようなマスコット)。どれも口の形 (aa ih ou ee oh) と、上胸以外の骨がある。人型の 2 体は袖のコンストレイントもある。**規約は 4 つともミニと同じ** (個人は非営利に限り、YouTube 可、改変は要問い合わせ、調整と形式の変換は可、クレジット不要。VN3 の個別条件を読み比べた)。ほかの zip は Live2D、FaceRig/Animaze、コミPo、PowerPoint 用で、Shosa には使わない。
  - サビを人型の 2 体に載せて撮った (`out\edge\runs\models-full.mp4`。カメラ `-Cam 0,1.3,4.8 -At 0,0.75,0`): 手拍子・指差し・V・お辞儀がそのまま読め、2 頭身で出ていた腕のめり込みが無い。通常の姿は踊りに向かない (歩く型は高さ 0.29 m で腕が短い、飛ぶ型は休みの腰が 1.26 m にあり、three-vrm が腰の動きを拡大して画面の外へ浮く)。
- **2 頭身でのずれ**: Shosa は標準の大人の骨格で解き、プレビューは角度だけを VRM に移すので、腕が体や顔にめり込む所がある。ユーザーの指摘「ですわで腕が不自然に曲がる」→ `chin.elbow(side)` にした (VRM ではまだ見ていない)。

**モデルの着せ替え (2026-11-22、DESIGN.md 114)**: 設定 `shosa.models.folder` (下 3 段までの `.vrm`) と、`dancer` の行の VRM のパスの上で Ctrl+Shift+Up/Down (`shosa.nextModel` / `previousModel`、文脈キー `shosa.onModelPath`)。`.shosa` のフォルダーからの相対パスを `/` で書く。ホストの試験は通った。ユーザーが VS Code で押して見るのはこれから。端で折り返さない (ユーザー決定)。設定画面に Lily# と同じ形の「Choose a folder…」リンク。
**キャラクターの背丈 (DESIGN.md 115)**: `dancer … "zundamon.vrm" height 1.5m`。倍率 (`scale`) はユーザーが退けた (試行錯誤になる)。背丈は髪・耳を含む一番上まで。ついでに、プレビューで `at` の立ち位置がキャラクターの脚の倍率で縮んでいたのを直した。ユーザーが自分の曲で見るのはこれから。
**腕のめり込み (DESIGN.md 116)**: プレビューがキャラクターの胴と頭をメッシュから測り、毎コマ、まず肘を肩–手首の線のまわりに振り (手は動かさない)、残りは肩で外へ回す (30 度まで)。`preview\clearance.js`。ずん子とミニで撮って、埋まっていた手と前腕が出ることを確かめた。案 2 (キャラクターの体格で解く) は未着手。

**マイクを持って歌う (DESIGN.md 117)**: `dancer … sings melody mic right` (`left`、`both`)。歌うフレーズの間だけ持つ腕が口元 (優先)、間は行どおりにマイクを持って踊り、行が何も言わなければ腹の前で構える。歌の間に持つ腕へ書いた語は SH2018。プレビューはマイクを描き、指を握り、キャラクター自身の口へ腕を寄せる (`preview\mic.js`)。書き出しにマイクと指は入らない。ユーザーが VS Code で見るのはこれから (拡張を入れ直す)。試しは `out\mic\` と `out\pv\harness-mic.html`。

**ジャグリング (DESIGN.md 118)**: `dancer … juggles balls` (`clubs`、`rings`) と `juggle { every 1/2  3:4 | 531:3 3:1 | }`。サイトスワップはそのまま書く (`(4,2x)*`、`[32]1`)。くっついて書いた語は 1 つの投げの並びで、語の境目で宙の球が次のパターンに合うかを見る (SH2019、合わなければ切り替えの投げを勧める)。1 周以下の語は「つなぎ」(単独で正しくなくてよい)。部品は `Shosa.Core\Semantics\Siteswap.cs` (記法と正しさ)、`Shosa.Core\Motion\Juggling.cs` (時刻表、手の輪、球の放物線)、プレビューは `editors\vscode\src\preview\juggle.js`。見本 `out\juggle\juggle.shosa`、キャラクター付き `out\juggle\vrm.shosa`。ユーザーが VS Code で見るのはこれから (拡張を入れ直す)。技は `@mills` `@windmill` `@reverse` `@penguinCatch` `@clawCatch` `@backThrow` `@backCatch` `@underThrow` `@halfShower` (片手はいつも外から高く、もう片手は内から低く、118.48、見本 `out\juggle\halfshower.shosa`) `@takeouts` (118.49、2026-11-24: 423。払い始めに自分の側から 3 を相手へ投げ、中央へ落ちてくる自分の 4 を素早く払って反対側へ運び、一度止めて、球が額のすぐ前を通る大きな一回りで自分の側の外から下へ回し (2)、体の内側から次の 4 を投げ上げる。その下で相手の手が 4 を上げる。球の役割は固定: 右が払うのは球 0 (赤)、左は球 2 (黄)、外から投げる 3 は球 1 (青、テニスの球のように外から外へ高く)。4 は体の中心から投げて中心で受け、一回りの手は反対の手が 3 を投げ上げる時にその高さで自分の側の外を通る。一回りは曲線 1 本をなめらかな速さで回る。払って取る手のひらは外向き (`Style.Outward` = 5、プレビューも) で、投げの直前まで返さない。一回りの頂上と青の頂点、払って取る所と青を投げる所を、高さと時刻で組にしている (正面からは頂点近くの青と反対の手の 4 が重なって見える: 前後には 20 cm 離れる)。run の始めの持ち方で決める (`TakeoutBalls`)。一回りの底は低く (骨盤の 4 cm 上)、払って取る所は取る手の側へ 20 cm、青は高めに早く受けて下げて弧で振り上げ、投げた手は斜め上へ上がってから斜め下へ払って 4 を取る。一回りは顔の近く、4 は払った腕の下で交差して低い所から投げる (2026-11-24、ユーザーの指摘。腰を横へ傾けるのは払いを肘の弧にしてから不要になりやめた)。腕の下から 4 を投げる時、払った腕は持ったまま止まらず弧へ上がり始め、投げる腕も球と一緒に上がる (ほぼ同時、`TakeoutRoundStartSpeed`、`TakeoutUnder*`)。払って取るのは肘のあたりを中心にした平らな弧で、青を投げた外から肘を水平に回して体の近くへ (`SwipeAlong`、止まる所は体の中心)。その間、肘の x は肩から外 0.16 m に留める (`Juggling.SwipeHold` と Solver の `ElbowOut`、測る `out\juggle\swipeelbow.py`)。左右交互。動きはユーザーが何度も直して決めた。**テイクアウトはユーザーが「いったん完了」とした (2026-11-25)**。越える球 (3) は受けてから下げて振り上げて投げる (その間だけ手のならしを弱める `TakeoutCrisp`。測る `out\juggle\throwup.py`)。続けるには語を並べる: 同じパターンのテイクアウトの語が続けば 423 は語をまたいで続く (`423:4@takeouts 423:4@takeouts`、2026-11-25。前は語ごとに頭からで `423:4~@takeouts | :2 3:2 |` と書く必要があった)。見本 `out\juggle\takeouts.shosa`、測る `out\juggle\run-takeouts.ps1`。腕全体をなめらかに (2026-11-24 の最後、118.49 の終わり): 手の道をガウスでならす (`TakeoutSoften`)、一回りを外へ 0.50 m まで、払った手と相手の肘のすれ違いで減速しない (頂上を早める・止まる所を上げる・プレビューがキャラクターの腕を解き直す `juggle.follow`)。測る `out\juggle\armsmooth.py`・`handspeed.py`・`roundout.py`、`out\pv\passelbow.py`。続けて、一回りは顔の前の垂直面で前腕がその面を回る (ベスト・キッドの「拭く」、`TakeoutPlaneAhead`・`RoundPlane`・Solver の `RoundElbowAhead`・プレビューの `juggle.plane`、測る `out\juggle\foreplane.py`)。一回りの間、肘はゆっくり外へ (Solver の `RoundElbowFrom`/`To`・`RoundThrough`、プレビューの `PLANE_SIDE_SLACK`)。その後、肘を 95 度に保って肩で回す形に (Solver の `FixedElbowAngle`・`FixedElbowDown`、プレビューも同じ角度、118.49 の終わり)。ユーザーが見るのはこれから (拡張を入れ直す: プレビューも変えた)。その後、顔の前は腕の形そのもの (`Juggling.ArcOut`: 上腕水平で肩のまわりを外へ、前腕は真上、外で前腕を開いて下ろす)。2026-11-25、腕全体をなめらかに: Solver の `Pose` がテイクアウトの間だけ両腕を時間でならす (`SoftenTakeoutArms`、0.05 秒) と、下ろす時間を長く (118.49 の最後。測る `out\juggle\armflow.py`)。同日 6 つ目のセッション、一回りで手の奥行きが跳ねる件 (ユーザー) を直した: 本命はプレビュー (`arms.js` が手を胴の前へ押し出す分を胴の横 6 cm で急にやめていた → `BEFORE_TRUNK` 0.45 m かけて)、人形は `ArcOut` の回し・開き・下ろしを重ねる (`EasedRamp`) と、奥行きだけ長めにならす (`TakeoutDepthSoften` 0.08 秒)。続けて、顔の前を通る手を高く (`ArcDrop` -8 度、`TakeoutStopDown` -0.28: 頂上 0.77 → 0.81 m)。測る `out\juggle\zflow.py`、`out\pv\zworked.py` (キャラクター、`run-elbows.ps1 -Clip` で前後)。その次の指摘 (赤を低く、反対の手と同時に上がる、払った腕の軸の回転): 4 を拍の 0.3 遅く放す (`TakeoutHighLater`: 頂点 0.86 → 0.75 m、青 0.85・左手の球の弧 0.90 より下)、下ろす間は肘を腕の真下へ (`ElbowAside`: 上腕の軸まわり 606 → 413 度/秒、わきが閉じる)。測る `out\juggle\redblue.py`・`armtwist.py`・`elbowpole.py`。さらに次の指摘 (払う 2 つの球がお互いを回る軌跡をはっきり、ミルズのように腕を交差): 下から投げる所を反対側へ (`TakeoutUnderCross` 0.28、`TakeoutHighAhead` 0.14、`TakeoutUnderHigh` 0)、上の腕を反対側まで運ぶ (`TakeoutCarryTo` 0.20、`ArcFrom` -50)。腕の届く範囲で頭打ち (手は中心から 13 cm 向こう)。測る `out\juggle\orbit.py` (軌跡の絵 `out\juggle\orbit.png`)。次の手は胴を交差の側へ回すこと。続けて「払って取った後、手を反対側の下の方へもう少し伸ばす」: `TakeoutCarryTo` 0.30・`TakeoutCarry` 0.14・`TakeoutStopDown` -0.20、`ArcOutFor` 0.27・`ArcRampFor` 0.16 (手は中心の 9 cm 向こう、8 cm 低い所で折り返す)。テイクアウトの並びが行の終わりや休みで終わると最後の手がぐるぐる回る件も直した (`_takeoutNext` を「投げるはずだった時刻」に。`423:3@takeouts` を並べて書くのは正しく、ほかは同じ動き: 測る `out\juggle\cycles.py`)。★ **色**: ユーザーは払わない球 (球 1、プレビューでは青) を「黄」、払うもう片方 (球 2、黄) を「青」と呼ぶ: 役で話す。(下の問いはこれで解けた: 「青をもつ反対の手」= もう片方の払う球を持つ手。) 前に聞いていたこと: ユーザーの言う「青をもつ反対の手」は、赤を投げる時に左手が持っている黄のことか、1 拍前に投げて赤の上を越える青のことか (青の投げを赤と同時にするのは 423 ではできない。118.49 の最後)。顔の前の弧のわきの開き (上腕水平) は手の高さと引き換えなのでそのまま。**ユーザーの目はまだ** (拡張は入れ直した)。もっと高くするなら肘の角度 (いま 84〜99 度) との兼ね合い: 前腕を真上のまま上腕を上げると肘が開く。Burke's Barrage・Boston Mess・Rubenstein's Revenge・Chops は調べて解釈が要るので未着手、118.48 に要点) `@tennis` (テニス: 1 個だけ外から高く上を越えて往復、ほかは内から低く、118.45・118.46。重なりは正面から見た距離で測る `FRONT=1`、見本 `out\juggle\tennis.shosa`。ユーザーが見るのはこれから。名前の決まりは 118.41: 全体の技は通り名 1 語、片方だけの技は + Throw / Catch の camelCase。118.12、背中は 118.38・118.39、見本 `out\juggle\tricks.shosa`) と `@windmill` (118.13、見本 `out\juggle\windmill.shosa`)。441 で球どうしが触れていたのを直した (118.15: 同じ手に戻る投げは前の内で投げ、後ろの外で受ける。ユーザーが見るのはこれから)。クラブの手 (118.16: 受けて投げるのは手のひらが上、持つ間だけ少し返す、柄は親指と人差し指の間) とペンギン (118.17: 腕を伸ばし、肩を回して腰の少し後ろで受ける) を直した。ミルズメスの肩の揺れを止めた (118.23)。ミルズの 1 投目の球は、手が球の道に沿わず自分の道で横切って受ける (118.24)。3 投目も 1・2 投目と同じ向き (左から中心へ) に投げる。代わりに右手は右の外まで回らなくなった (118.25)。人形の上腕の内向きをゆるくし、プレビューの肘の角とめり込みよけの肩の回しを全コマぶん先に求めてならした (118.26。キャラクターの上腕の内向きは体格のせいで変わらない)。キャラクターの腕を測るのは `out\pv\run-elbows.ps1` と `out\pv\elbows.py`。背中と腰の傾きを逆にする案は前腕が突き抜けて退けた。1 投目の投げる所を左へ (表 0.42、届く範囲で頭打ち。118.27)。ペンギンの受けをさらに直した (118.22: 投げで腕を球と一緒に振り上げる。118.21: 受けた後の手を腰から離す。118.20: 肘を伸ばしきってから手首を回す、受ける側の肩が前。118.19: 回しすぎない・手首を戻してから肘。118.18: 肩 43 度、腕のねじりを増やし、手首を内へ折って手のひらを外、親指は後ろと外)。ユーザーが見るのはこれから。残り: 頭が球を見る、同期と非同期の切り替えの提案。**長さのない語は書いた投げそのまま** (`every 1/2  3 3 531 531 4 3`、`531` は 1 周だけ)、長さのある語は繰り返し、投げの格子は語をまたいで続く (118.47、2026-11-24。118.11 の格子の件も直った)。**未決: ほかの踊り手と合わせるには小節線が要る件は、ユーザーが後で検討する**。

**プレビューのカメラ (DESIGN.md 119、2026-11-23)**: フッターの Camera → Fit (F)、Zoom・Height・Angle、Reset。Fit は譜全体のキャラクターと宙の道具が入る一番近い距離へ。視点はページの状態に残り、MP4 もそこから撮る。ユーザーが VS Code で見るのはこれから (拡張を入れ直す)。ミルズは 118.12 の後半 (2026-11-23) で大きく直した: 球の面 0.33 m、1・2 投目は拍より早く投げて高さを揃える、肘は左右に留めて前腕が回る、めり込みよけの肘の振りは曲ごとに先に求めてならす (`clearance.js` `elbowSwings`)、ミルズの間はプレビューでキャラクターの腕を自分の体で解き直す (`arms.js`)。ずん子では肘の x はまだ 0.2 m ほど動く (体格の限界、118.12 の最後)。
**ミルズを手本にほかの技 (2026-11-23、DESIGN.md 118.28〜118.30)**: ウインドミルは背中を上の腕の側へ傾けたまま、上の手は球の道を横切って受け、表を届く所へ寄せ、上の手の輪は投げより下へ回らない (肘の加速度 19 → 12、前腕どうし 10 → 15 cm、プレビューで 2 種の投げの頂点を揃える)。リバースはミルズと同じ止まらない輪 (折れ 141 → 56〜97 度)。クローの直後のペンギンの受けは、自分の投げから 0.15 秒より短ければふつうに受ける (毎秒 11 m の跳びを直した)。測る道具 `out\juggle\windmill.py`・`wmframes.py`・`handacc.py`、撮る `out\pv\run-shots.ps1`。背中・足の下は止まらずに振り上げ、肘の向きを前後の時間で混ぜる (肘の加速度の最大 241〜272 → 74〜76。118.31、測る `out\juggle\window.py`)。球のカスケードも止まらない輪 (118.32。リングとクラブは前のまま。手の加速度の最大 97 → 68、ずん子の肘の加速度の最大 25 → 12、測る `out\juggle\whole.py`)。ウインドミルの腕の下からの球が上の手を突き抜けていた (118.33): 上の手は球が来る前に上を通って右肩へ戻り手前に畳み、肘を引く (`Juggling.WindmillPull`、クリップの `juggle.pull` でプレビューの腕も)。左手は空いた所を上がる。その後ユーザーの指摘を 3 回受けて、いまは: 上の手は腕の下からの投げの 0.12 秒後まで、投げた所より 30 cm 内 (踊り手の左) で受けた高さに待ち、前腕を体に寄せる (`WindmillPull`、人形は手を 18 cm 寄せ、プレビューは胴の前の縛りを外す)。球は上の手の右 (踊り手の右) を上がる (ずん子で 8〜10 cm、`out\pv\pass.py`、まとめて `out\pv\run-windmill.ps1`)。ミニはまだ (腕が短く、球が手の右 2 cm、球どうし 4.3 cm)。下の手 (左) は肘を止めて前腕を水車のように回す (118.34、`Juggling.Wheel`、クリップの `juggle.wheel`、プレビューは肘を止めた点へ。測る `out\juggle\wheel.py`)。ミニは前腕どうしが重なる (0.7 cm): 次の課題。上の手 (右) は投げの前に自分の側で下がって球と一緒に振り上げる (118.35)。上の手も円で回す案は 3 通り試して腕か球が当たり、ユーザーが「腕が重ならないのを優先」と決めたのでやめた。測る `out\juggle\ballarm.py`、`out\pv\ballarm.py`・`balls.py`・`fore.py` (`harness-elbows.html` が球の位置も書く)。その後、上の手は半円で左へ・まっすぐ右へ戻り、腕の下からの球は寄せた手へ体の側に投げる (118.36)。**ウインドミルはユーザーが「完成」と言った (2026-11-24)**。**投げたら目が宙の一番高い球を見る** (プレビューの `vrm.lookAt`)、とても高い球では首が 20 度まで後ろへ (人形、118.37、見本 `out\juggle\look.shosa`)。続けて、一回りは顔の前の垂直面で前腕がその面を回る (ベスト・キッドの「拭く」、`TakeoutPlaneAhead`・`RoundPlane`・Solver の `RoundElbowAhead`・プレビューの `juggle.plane`、測る `out\juggle\foreplane.py`)。一回りの間、肘はゆっくり外へ (Solver の `RoundElbowFrom`/`To`・`RoundThrough`、プレビューの `PLANE_SIDE_SLACK`)。その後、肘を 95 度に保って肩で回す形に (Solver の `FixedElbowAngle`・`FixedElbowDown`、プレビューも同じ角度、118.49 の終わり)。ユーザーが見るのはこれから (拡張を入れ直す: プレビューも変えた)。残り: リングとクラブはカスケードの「止まって振り上げる」まま (ユーザーが合わせた振り)。ミニのウインドミルは球どうし 5.3 cm (まだ触れる)。

**EDGE の実験は終わった (2026-11-22、ユーザー決定: EDGE には頼らない)**。曲だけ → 要所の固定 → 固定を増やす → 描き直し (SDEdit) → 固定を長く、の順に試した (DESIGN.md 110〜113)。ユーザーの評: 曲だけは「くらげ」、固定は痙攣するか、固定していない間に EDGE が学習データのヒップホップの振り (肩を張る、しゃがむ、あさっての方へ腕) を入れて「.shosa のとおりに動かす」意図に反する。**Shosa が一番良い** (「よく練習した宴会芸」)。「ダンスはタイミングよくポーズを決めることの連続」。道具 (`tools\edge\`) と環境 (`out\edge\`、約 20 GB) は残してある。

**次の一手 (未決定。ユーザーに聞く)**: 自然さは Shosa 自身で上げる。~~腕も決めを保ってから動く (DESIGN.md 113.3)~~ はユーザーが取らなかった: 「いまの決めポーズはそれほど悪くない。ぴったりのタイミングで一瞬でもぴたっと決めている。長く続けると戦隊ヒーローの登場シーンになる。実際のダンスでも完全に静止する期間はごくわずか」(113.4)。良し悪しを測る数は手首の反し (113.2) と手首の加速度 (112.2)、最後はユーザーの目。

## それまでの現在地 (2026-11-20 の終わり)

方向は「YouTuber に見せる」(ROADMAP 2 節): AI が作った曲や録音に合わせて VRM の女の子が歌いながら踊る動画。この日にしたこと (DESIGN.md 94〜97 節):

- **書いていない段は凍らない** (94 節): 息、体重の左右の寄り、腕に付いていく胴と頭。既定で入る。ユーザーが見て「だいぶ自然」、揺れを 1.6 倍に。試験のプロセスでは切る (`Solver.LifeByDefault`)。
- **手を合わせても貫通しない** (95 節): 書き出しの手の骨を、両手が近いと平行に。`clap` の手首を 5 cm。頭上から下ろすときの肘の裏返りを直した。
- **プレビューに VRM のキャラクター** (96 節): `dancer alice humanoid "girl.vrm" on lead` (ユーザーの案で `.shosa` に書く)。three-vrm 3.5.5。CSP に `blob:` (色が付かなかった)。ユーザーが VS Code で見た: 「すごい、とても面白い」。見本は `out\vrm\dance.shosa`。
- **録音から作った曲で踊る** (97 節): 曲の隣の `NAME.orecchiante.json` を Shosa が直接読み (ユーザー決定)、拍ごとのテンポで録音に合わせる (`Shosa.Core\Music\RecordingSidecar.cs`)。見本は `out\ito\ito.shosa` (糸 (Bank Band)、曲は OneDrive の絶対パス)。
- **音は Lily# で混ぜ、Shosa はそれを鳴らす** (97.3、ユーザー決定)。Lily# への依頼 3・4 を出した (`docs/repro/REQUESTS.md`): 書き出しが約 0.07% 伸びる件、歌声が録音の揺れに付いていかない件、相談として混ぜた音のファイル名を隣のファイルに。

- **プレビューと MP4 で録音を鳴らす** (97.5): 拡張が録音を読んで webview へ、`preview/recording.js` が `offset` から鳴らし、鳴っている間は録音が踊りの時計。MP4 の音は録音とサンプル単位で一致。ユーザーが `out\ito\ito.shosa` を VS Code で聞くのはこれから。

- **リリースの準備** (ROADMAP 第 4 段階): 最初の版は 0.3.0、win32-x64 だけ (ユーザー決定)。`editors\vscode\CHANGELOG.md` を書いた。出すのは本物の Lily# でミキサーを確かめてから。
- **Lily# の音を 1 本ずつ受け取り、プレビューのミキサーで混ぜる** (98 節): `src/stems.ts` (Lily# の exports の `renderStems`)、`preview/stems.js` (鳴らす・混ぜる・`OfflineAudioContext` で描く)、フッターの **Mixer**、ヘッダーの **Audio** (MP3／WAV を Lily# の `writeAudio` で)。録音とクリックの見立てで、MP4 と混ぜた音が 0 標本。

- **曲を読むのは Lily# の `lysc`** (92.1): `Shosa.Music` (`shosa-music`、GPL) をやめた。Shosa は全部 MIT、リポジトリだけでビルドできる。`lysc` は `SHOSA_LYSC` → PATH → VS Code の Lily# 拡張の順に探す。拡張は Lily# の exports の `lyscPath` を `SHOSA_LYSC` で渡す。前から落ちていた試験 1 件は見本 `turning.lys` が古い規則 (セクションでテンポが戻る) に頼っていたため。343 件全部通る。

**次の一手**: (1) ミキサーは本物の Lily# で動いた (オーナー、依頼 4 は done)。録音の行の並びは直した (98.4)。楽譜の行の並びは Lily# の依頼 5 で直り done (オーナーが確かめた)。次はリリースへ (ROADMAP 第 4 段階。README に「Preview features」の節を足した: VRM・録音・Mixer・Audio。Mixer と Audio に要る Lily# は 0.17.0 以上と README・CHANGELOG・Mixer の文言に書いた。残るのは Lily# 0.17.0 を Marketplace に先に出すこと (準備中) と、Shosa の vsce publish)。(2) 依頼 3 はユーザーが Lily# で書き出し直したら Shosa 側で測って done に。(3) 歌詞に合わせた口の動き: Shosa 側は済み (2026-11-21、DESIGN.md 99。`dancer … sings melody`)。依頼 6 は入り、本物の Lily# の lysc で `out\sing6\sing.shosa` (walkthrough の `first-song-ja-short.lys` の写し) を通し、`.vrma` を three-vrm で見て done に (DESIGN.md 99.4)。ま・ば・ぱの前で唇が閉じるようにした。残りはユーザーの目 (Lily# の拡張を `sung` のある版に入れ直してから VS Code のプレビューで)。(4) 歩きの足 (93.1): 前への歩は直した (2026-11-21、DESIGN.md 100: 後ろ足がかかとを上げ、腰は歩ごとにしゃがまない)。ユーザーに `out\walkfeet\feet.shosa` か `samples\walk.shosa` を VS Code のプレビュー (VRM) で見てもらう。横への歩と交差は測って直さなくてよかった (100.3)。書いていない腕は歩くと振れる (ユーザーが決めた。DESIGN.md 101)。歩くと腰は前の脚と回り、肩は逆へ回る (DESIGN.md 102)。ユーザーが見て「後ろ足が離れるのが遅い」→ 直した (DESIGN.md 103)。「運ぶ足のつま先が上を向きすぎる」→ 直した (DESIGN.md 104)。ユーザー「だいぶ自然になってきた」→ 膝の曲げの時刻を直した (DESIGN.md 105)。「腕は前が速く後ろが遅い、膝がぎくしゃく、振り出した膝が伸びるのが遅い」→ 直した (DESIGN.md 106)。「最初と比べるとだいぶ自然。余地があれば直して」→ 立つ脚が反対の足の通るときに伸びる (DESIGN.md 107)。立った所からの最初の歩の膝の段 (106.3、107.3) は調べて直さないことにした (DESIGN.md 108)。測るスクリプトの形は 106.1 (コマごとの膝と腕の角度)。ユーザーの次の目を待つ。(5) MP4 の形を選べる (View・16:9・9:16 の Shorts。DESIGN.md 109)。ユーザーの目はまだ。(6) Lily# 0.17.1 は出た (2026-11-21 に確認) ので、Shosa の公開 (vsce publish) はユーザーが決めれば出せる。詳しくは ROADMAP 2 節の「次の一手」。

試し方のメモ: **窓なしの Chrome は `--user-data-dir` のキャッシュから古い `dist\preview.js` を使うことがある**: プレビューを変えたら、撮る前にその場所を消す (DESIGN.md 118.10)。VRM の見え方は `out\pv\harness.html` (プレビューのページに言語サーバーの clip を流す。CSP は本物を写す) を窓なしの Chrome で。録音の再生と MP4 は `out\pv\harness-rec.html` (`tools\frame_server.py` は要求を記録しないので、Chrome を `--enable-logging=stderr` で起こしてページの誤りを見る。97.5)。音の時刻は ffmpeg と Orecchiante の `.venv` の numpy で (DESIGN.md 97.4)。ミキサーと混ぜた音は `out\pv\harness-stems.html` と `tools\measure_stems.py` (98.3)。

## 最初に読むもの

- `docs/ROADMAP.md` — 開発計画と現在地、次の一手。
- `docs/DESIGN.md` — 設計の決定とその理由、試験の結果。
- `docs/GRAMMAR_FOR_LLM.md` — 言語の全体 (語彙表から生成。手で直さない)。
- `docs/FOR_AGENTS.md` — Shosa を使う側の AI エージェント向けの導入手順 (手で書く。出力の欄や CLI を変えたら直す)。

## セッションの終わりの義務 (ユーザー決定、2026-11-14)

各セッションの終わりに、**次は会話を続けるほうが有利か、コンテキストをクリアして新しく始めるほうが
有利か**を、理由を添えて報告する。判断の材料:

- 次の作業が、この会話の中にしかない知識 (未記録の調査結果、試行錯誤の経緯) に頼るか。
- 会話が長くなり、要約や古いツール出力で文脈が劣化していないか。
- docs が現状に追いついていて、新しいセッションがそこから始められるか。

クリアを勧めるときは、その前に、会話の中にしかない知識を docs (上の 3 つ) に書き出しておく。

**判断を「クリア」に偏らせない** (ユーザーの指摘、2026-11-15: ほとんどいつもクリアを勧めていた):

- **docs に書き出したことは、クリアする理由にならない。** 書き出しは、クリアしても失うものを減らすだけ。
  クリアする理由は、続けると損をすること (文脈の劣化、要約で失われた細部、次の作業と無関係な大量の出力) だけ。
- **続ける利点を必ず数える**: 次の作業に要るコードやファイルを、この会話でもう読んでいるか。
  ユーザーが決めることへの答えを待っていて、答えが来ればすぐ実装に入れるか (案を書いた本人なら意図も説明できる)。
- 会話が短く、要約がまだ起きておらず、次の作業がいまの作業の続きなら、**続けるのが既定**。
- クリアを勧めるのは、たとえば次の場合: 要約が何度か起きた、次の作業がいまと別の領域、会話の前半の試行錯誤が誤った前提を残している。
- 報告では、続ける利点とクリアの利点を両方挙げてから結論を言う。

## 作業の決まり

- 語を足す・変えるときは `Shosa.Core/Semantics/Vocabulary.cs` の表と `Binder.cs` を直し、
  `shosa grammar -o docs/GRAMMAR_FOR_LLM.md` で文法書を作り直す (試験が一致を見張る)。
- 動きを変えたら `shosa sheet` の PNG を自分で見て確かめる。左が青、右が赤。
- 計画が変わったら `docs/ROADMAP.md`、設計の決定は `docs/DESIGN.md` に書く。

## コマンド

```
dotnet build Shosa.slnx         # dotnet test は Shosa.Cli を作り直さない。shosa.exe で確かめる前に必ず build する
dotnet test Shosa.slnx          # VS Code が Shosa.Lsp\bin\Debug を掴んでいて失敗するときは: dotnet build Shosa.Cli; dotnet test Shosa.slnx -c Release
Shosa.Cli\bin\Debug\net10.0\shosa.exe check samples\fighter.shosa                    # score の一覧と長さ
Shosa.Cli\bin\Debug\net10.0\shosa.exe sheet samples\fighter.shosa -o out\fighter.png # score ごとに out\fighter-Idle.png … (名前のない score は out\fighter.png)。--score 名前 で 1 つ
Shosa.Cli\bin\Debug\net10.0\shosa.exe sheet samples\walk.shosa -o out\walk.png
Shosa.Cli\bin\Debug\net10.0\shosa.exe check samples\dance.shosa                   # 曲 (samples\song.lys) に合わせる。Lily# の lysc が読む (SHOSA_LYSC、PATH、VS Code の Lily# 拡張の順に探す。DESIGN.md 92 節)
Shosa.Cli\bin\Debug\net10.0\shosa.exe midi samples\dance.shosa -o out\dance.mid   # 曲を踊りの順とテンポで。wav は --soundfont FONT.sf2
Shosa.Cli\bin\Debug\net10.0\shosa.exe check samples\turning.shosa                 # 途中でテンポと拍子が変わる曲 (samples\turning.lys)。DESIGN.md 21 節
Shosa.Cli\bin\Debug\net10.0\shosa.exe bvh samples\walk.shosa -o out\walk.bvh
Shosa.Cli\bin\Debug\net10.0\shosa.exe gltf samples\walk.shosa -o out\walk.glb    # blender_check.py は .glb も読む
Shosa.Cli\bin\Debug\net10.0\shosa.exe vrma samples\walk.shosa -o out\walk.vrma   # VRM モデルに載せて見る手順は DESIGN.md 10 節
& 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe' -b --python tools\blender_check.py -- out\walk.bvh out\blender\walk.clip.json out\blender\walk   # DESIGN.md 9 節
& out\tools\godot\Godot_v4.7.2-stable_win64_console.exe --headless --path out\godot\proj -s C:\MyProj\Shosa\tools\godot_check.gd -- walk.glb C:\MyProj\Shosa\out\godot\walk.clip.json   # Godot での確認。先に --import。スクリプトとクリップは絶対パス (Godot の作業フォルダーはプロジェクト)。pwsh の MCP コンソールからは `cmd /d /s /c "… < NUL > log 2>&1"` で (入力待ちで固まる)。DESIGN.md 42 節と 43 節
& out\tools\godot\Godot_v4.7.2-stable_win64_console.exe --path out\godot\proj -s C:\MyProj\Shosa\tools\godot_view.gd -- fighter.glb C:\MyProj\Shosa\out\godot\combo.png --animation Combo --on character.glb --view side   # Godot が再生する姿のコマ (棒の骨格と、--on でキャラクター)。--headless では描けない。BoneMap は tools\godot_bonemap.gd。DESIGN.md 46 節
tools\godot_editor_probe.gd   # Godot のエディターの画面 (取り込みの画面、骨の対応) を開いて撮る。エディターのプラグインとして置く。使い方は頭のコメント。DESIGN.md 53.2
cd editors\vscode; npm run build; npm run check; npm test   # npm test はプレビューのシンセ (sound.js) の試験
code --extensionDevelopmentPath=C:\MyProj\Shosa\editors\vscode C:\MyProj\Shosa\samples   # 拡張を読み込んだ VS Code
tools\deploy-extension.ps1   # 拡張をパッケージにして、この PC の VS Code に入れる (-SkipPublish: サーバーは前回のまま。C# を変えたコミットの後には使わない: 古いサーバーが入る。DESIGN.md 97.5。-NoPack: 入れるだけ)。あとは各ウィンドウで Reload Window
tools\test-extension-host.ps1   # 入れた拡張を実際の VS Code (空のプロファイル、窓が数秒開く) で試す: Copilot 向けの道具 3 つ、保存前の編集、ターミナルの shosa。-Repository で editors\vscode の拡張。DESIGN.md 45 節
dotnet run -c Release --project tools\perf -- scratch\Zunda-to-Metan-no-Jikoshokai.shosa --find "up.fwd(15"   # 編集 1 回のコストを段ごとに (サーバー側。DESIGN.md 120.1)
tools\perf\bin\Release\net10.0\Shosa.Perf.exe --compare out\pv\corpus @(Get-ChildItem samples\*.shosa, scratch\*.shosa, out\juggle\*.shosa, out\vrm\*.shosa, out\mic\*.shosa, out\walkfeet\*.shosa, out\sing6\*.shosa | % FullName)   # ソルバーと束縛の出力が控えと同じか (速くする変更の前に --dump で控える。DESIGN.md 120.6、120.14)
tools\perf\bin\Release\net10.0\Shosa.Perf.exe --bind scratch\Zunda-to-Metan-no-Jikoshokai.shosa   # 束縛だけ、2 秒温めてから 1000 回 (中央値・最小・割り当て。DESIGN.md 120.14)。型ごとの割り当ては --allocations FILE --binder
out\pv\run-perf.ps1 [-Messages]   # プレビューのページで編集 1 回のコスト (窓なしの Chrome)。-Messages はサーバーの本物のパッチで (先に dotnet build -c Release tools\perf)
tools\pack-extension.ps1     # パッケージだけ: artifacts\extension\shosa-win32-x64-<版>.vsix (サーバーと shosa を .NET ごと同梱。Lily# は入れない。DESIGN.md 24 節。THIRD-PARTY-NOTICES.txt は tools\third-party-notices.ps1 が毎回作る。87.7)
```
