// ログ出力(ILogger / LogWarning)に使う
using Microsoft.Extensions.Logging;

// この配線が属する名前空間(AllowedHosts の規則と同じ場所)
namespace IncidentInsight.Web.Models.Validation;

/// <summary>
/// <c>AllowedHosts</c> の設定値を検査し、運用者向けの警告 2 本を出す。
/// </summary>
/// <remarks>
/// <para><b>なぜ <c>Program.cs</c> から出したのか。</b> この組み立ては
/// <c>if (!IsDevelopment())</c> の中にあり、書いたままだとテストから 1 行も走らない
/// （実測で、いちばん危ない分岐の文面を反対の意味へ差し替えても全件緑のまま通った）。
/// 加えて<b>呼び出し口が 2 つになった</b> ——起動時と、設定の再読み込み時（issue #264）。
/// 2 か所へ書き写すと、片方にだけ理由や文面を足す変更が通ってしまう（CLAUDE.md §6 DRY）。</para>
///
/// <para><b>置き場所は判定と同じフォルダ。</b> 文面の対応表（<c>PermissiveCauseMessage</c> /
/// <c>DeadEntryCauseMessage</c> / <c>DeadEntryFixAdvice</c>）も
/// <see cref="AllowedHostsPolicy"/> にあるので、「規則」と「その伝え方」を離さない。
/// 1 ファイルのために新しいフォルダを作らないのも同じ理由（§6「将来を見越した過度な抽象化を避ける」）。</para>
///
/// <para><b>同じ値で 2 度目以降は黙る。</b> 再読み込みの通知は
/// <c>AllowedHosts</c> が変わっていなくても届く（設定ファイルのどこを直しても鳴り、
/// ファイル監視は 1 度の書き込みで複数回鳴ることがある）。毎回出すと、
/// <b>本当に緩めた瞬間の 1 本</b>が同じ文面の山に埋もれる ——
/// <c>docs/security.md</c> が案内している「この警告が出ていないことを確認する」手順は
/// 件数ではなく有無を見るので、埋もれること自体は誤った安心にはならないが、
/// 「いつ緩んだか」を追えなくする。</para>
/// </remarks>
/// <param name="logger">警告の出力先。</param>
/// <param name="environmentName">
/// 起動している環境の名前。
/// <b>"in Production" と決め打たない</b> ——この警告は <c>!IsDevelopment()</c> で出るので
/// <c>Staging</c> でも鳴り、決め打つと Staging の設定ミスを本番の話と取り違える。
/// </param>
/// <param name="readCurrentValue">
/// <c>AllowedHosts</c> の現在値を読む関数（未設定なら <c>null</c> を返す）。
///
/// <b>値そのものではなく「読み方」を受け取るのが要点（レビュー指摘）。</b>
/// 呼び出し側が読んでから渡す形だと、<b>読み取りが錠の外</b>になる ——
/// 再読み込みが立て続けに 2 回届くと、A が新しい値を読んだ直後に横取りされ、
/// B が（さらに新しい）値を読んで「前回と同じ」で戻り、そのあと A が
/// <b>もう古くなった値</b>で警告を出して記憶を上書きしうる。記憶が実際の設定と
/// ずれると、<b>次に本当に緩めたときに重複抑止へ当たって 1 本も出ない</b> ——
/// issue #264 がまさに塞いだ fail-open が、競合の形で戻ってくる。
/// 読み取りごと錠の中へ入れれば「読んで・比べて・出して・覚える」が不可分になる。
/// </param>
public sealed class AllowedHostsWarningReporter(
    ILogger logger, string environmentName, Func<string?> readCurrentValue)
{
    /// <summary>検査そのものが失敗したときに残す記録の書き出し。</summary>
    /// <remarks>
    /// <b><c>docs/security.md</c> が運用者へ「これが出ていないことを確認せよ」と
    /// 案内している綴りなので、定数にして文書と突き合わせる（レビュー指摘）。</b>
    /// <c>Program.cs</c> に literal で置いたままだと、言い回しを変えた瞬間に
    /// <b>手順の grep が永久に空振りする</b> ——診断が静かに失敗している配備が
    /// 「きれい」と読めてしまい、この節が防ごうとしている誤った安心そのものになる。
    /// 突き合わせは <c>AllowedHostsWarningReporterTests</c> が行う。
    /// </remarks>
    public const string CheckFailedMessagePrefix = "Failed to check AllowedHosts";

    /// <summary>再読み込みの購読を張れなかったときに残す記録の書き出し。</summary>
    /// <remarks>役割は <see cref="CheckFailedMessagePrefix"/> と同じ。</remarks>
    public const string SubscribeFailedMessagePrefix =
        "Failed to subscribe to configuration reloads for AllowedHosts";

    /// <summary>1 本目（全許可）の警告を見分ける目印。</summary>
    /// <remarks>
    /// <b><c>docs/security.md</c> が運用者へ「配備後にこのログが出ていないことを
    /// 確認してください」と案内している綴りなので、定数にして文書と突き合わせる。</b>
    /// 役割は <see cref="CheckFailedMessagePrefix"/> とまったく同じで、
    /// literal のままだと言い回しを変えた瞬間に<b>手順の grep が永久に空振りし</b>、
    /// 全許可のまま動いている配備が「きれい」と読める ——この警告が防ごうとしている
    /// <b>誤った安心</b>そのものになる。
    ///
    /// <para><b>全文ではなく「書き出し」を定数にするのはなぜか。</b> 文面には
    /// <c>{Environment}</c> のような差し込みが入るが、文書側はそこを <c>…</c> や
    /// <c>N</c> と書いて読み手に説明する。全文を突き合わせると<b>文書が読みやすく
    /// 書いてあるというだけで赤くなる</b>ので、差し込みを含まない部分だけを見る。
    /// この目印は<b>出力される文面を実際に組み立てている</b>（下の
    /// <c>LogWarning</c> がこの定数を連結している）ので、写しではない。</para>
    ///
    /// <para><b>残っている境界。</b> 目印より後ろ（<c>in the {Environment} environment
    /// (current value: …)</c> の部分）を書き換えても、この突き合わせは落ちない。
    /// 文書はそこまで引用しているので、<b>その範囲の drift は規約とレビューで守る</b> ——
    /// 差し込みをまたぐ照合は上の理由で書けない。</para>
    /// </remarks>
    public const string PermissiveWarningMarker = "AllowedHosts is permissive";

    /// <summary>2 本目（一致しえない項目）の警告を見分ける目印。</summary>
    /// <remarks>
    /// 役割と「書き出しだけを見る」理由は <see cref="PermissiveWarningMarker"/> と同じ。
    ///
    /// <para><b>こちらは書き出しではなく途中の綴りを採る。</b> 文面は
    /// <c>AllowedHosts contains {Count} entry/entries …</c> で始まり、
    /// 先頭の <c>AllowedHosts contains</c> までしか採らないと<b>差し込みの手前で切れて
    /// 短すぎ</b>、この警告を特徴づけている「一致しえない」という言い回しが
    /// 1 文字も見られない。文書が引用しているのもそちらなので、
    /// 差し込みの<b>後ろ</b>にある連続した綴りを目印にする。</para>
    /// </remarks>
    public const string NeverMatchingEntriesWarningMarker =
        "entry/entries that can never match any Host header";

    /// <summary>検査そのものに失敗したときに残す記録の全文。</summary>
    /// <remarks>
    /// <b>文面を <c>Program.cs</c> に置かない（レビュー指摘）。</b> あそこは
    /// <c>if (!IsDevelopment())</c> の中なのでテストから 1 行も走らず、
    /// 「次の再読み込みまで古いかもしれない」と「起動時の値しか映さない」を
    /// <b>入れ替えても全件緑のまま通る</b> —— 運用者には実際と逆の縮退が伝わる。
    /// こちらへ寄せれば、検査側の全文は起動テストがそのまま照合する。
    /// </remarks>
    public const string CheckFailedMessage =
        CheckFailedMessagePrefix
        + ". The permissive/never-matching warnings may be stale until the next "
        + "configuration reload (issue #64).";

    /// <summary>再読み込みの購読を張れなかったときに残す記録の全文。</summary>
    /// <remarks>置き場所の理由は <see cref="CheckFailedMessage"/> と同じ。</remarks>
    public const string SubscribeFailedMessage =
        SubscribeFailedMessagePrefix
        + ". The permissive/never-matching warnings will only reflect the value seen at "
        + "startup (issue #64).";

    // 複数のスレッドから同時に呼ばれても、判定と記録が食い違わないようにする錠
    // (再読み込みの通知はアプリのスレッドプールから届き、起動時の呼び出しと重なりうる)
    private readonly object _gate = new();

    // 1 度でも評価したか。
    //
    // <b>この旗を外すと、いちばん警告が要る場合だけ黙る。</b> 未設定のまま起動すると
    // allowedHosts は null で、比較対象の初期値も null なので、旗が無いと
    // <b>初回の呼び出しがそのまま「前回と同じ」に当たり 1 本も出ない</b> ——
    // そのとき HostFiltering は ["*"] へ落ちて全許可（issue #64）なので、
    // 「警告が出ていない＝絞れている」という確認手順がそのまま誤った安心になる。
    // 旗を落とす変異は AllowedHostsStartupWarningTests の
    // UnsetValue_StillEmitsThePermissiveWarning が落とす（レビュー指摘。
    // 以前はどのケースも文字列を渡していたので、この不変条件に検出網が無かった）。
    private bool _hasEvaluated;

    // 直近に評価した値(同じ値で鳴り続けないための比較対象)
    private string? _lastEvaluatedValue;

    // 前回、1 本目（全許可）を出せなかったか。
    // <b>出せなかった側だけを次回へ持ち越すための旗。</b> 値ごと覚え直す形にすると
    // 「失敗した警告が永久に失われる」か「成功した警告まで毎回出し直す」のどちらかに倒れる
    private bool _permissiveFailed;

    // 前回、2 本目（一致しえない項目）を出せなかったか（役割は上と同じ）
    private bool _deadEntryFailed;

    /// <summary>
    /// 前回と違う値のときだけ、<c>AllowedHosts</c> を検査して警告を出す。
    /// </summary>
    /// <remarks>
    /// <b>初回は必ず評価する。</b> 「前回の値」が無い状態を「同じ」と扱うと、
    /// 未設定（<c>null</c>）のまま起動したときに 1 本も出なくなる ——
    /// それはまさに全許可の状態で、いちばん警告が要る場合。
    /// </remarks>
    public void ReportIfValueChanged()
    {
        // <b>判定・記録・出力をまとめて 1 つの錠の中で行う。</b>
        // 判定と記録だけを守って出力を外へ出すと、値の違う 2 回の評価が<b>出た順と逆に</b>
        // ログへ並びうる（A が "*" を記録した直後に横取りされ、B が実ホスト名を評価して
        // 何も出さず、そのあと A が "*" の警告を書く ——運用者のログでは「もう直した設定」に
        // 対して全許可の警告が最新として残る）。この仕組みの目的は「いつ緩んだか」を
        // 追えることなので、順序が狂うのはそのまま目的を損なう。
        // <b>代償は「待たされて困らない」ことではない（レビュー指摘。以前の記述は誤り）。</b>
        // 再読み込みの通知は OptionsMonitor が<b>登録順に同期で</b>呼ぶので、
        // この購読が先に登録されている分、ここで待つと
        // <b>その 1 回の通知にぶら下がる後続の処理がまとめて遅れる</b> ——
        // HostFilteringMiddleware 自身の再束縛だけでなく、同じ設定トークンに載っている
        // 他の設定の再束縛（レート制限・Identity・ログの絞り込みなど）も同じスレッドで
        // 順番待ちになる（レビュー指摘。以前の記述は影響先を 1 つに見積もっていた）——
        // 出力先が詰まる（ネットワーク出力のタイムアウト、止まったボリューム）と、
        // その間のリクエストは<b>古い許可リスト</b>で判定され続ける。
        // それでも錠へ入れるのは、外へ出すと記憶が実際の設定とずれ、
        // <b>次に本当に緩めたときに 1 本も出ない</b>（永続的な取りこぼし）ほうへ倒れるから。
        // 遅れは出力先のタイムアウトで頭打ちの一時的なもの、取りこぼしはプロセスの生涯
        // ——この比較で錠を選んでいる。<b>ここを広げる／外す人はこの比較をやり直すこと。</b>
        lock (_gate)
        {
            // <b>現在値の読み取りも錠の中で行う。</b> 外で読んでから渡すと、
            // 読んだ瞬間と記憶を更新する瞬間の間に別の再読み込みが割り込め、
            // 記憶が実際の設定とずれる（詳細はコンストラクタ引数の docstring）
            var allowedHosts = readCurrentValue();

            // 前回と同じ値か（初回は「前回」が無いので必ず違う扱いにする）
            var sameValue =
                _hasEvaluated && string.Equals(_lastEvaluatedValue, allowedHosts, StringComparison.Ordinal);

            // 同じ値で、しかも前回どちらも出し切れていたなら、何も出さずに戻る
            if (sameValue && !_permissiveFailed && !_deadEntryFailed) return;

            // <b>「値が変わった」と「前回失敗した分の出し直し」を分けて扱う（レビュー指摘）。</b>
            // 失敗した分だけを retry するのが要点で、両端の壊れ方を同時に避けられる:
            //   - 失敗しても値を覚えてしまう …… その警告はプロセスの生涯にわたって失われる。
            //   - 失敗したら値を覚えない …… 失敗が続く限り<b>成功したほうの警告まで</b>
            //     再読み込みのたびに出し直され、「本当に緩めた瞬間の 1 本」が
            //     同じ文面の山に埋もれる（重複抑止を置いた理由そのものが崩れる）。
            // 値は必ず覚え、<b>出せなかった側だけ</b>を次回の対象として持ち越す。

            // <b>2 本は互いに独立させる。</b> そのまま並べると、1 本目の書き込みが
            // 失敗しただけで 2 本目が<b>一度も試されない</b> ——起動時は普通そのあと
            // 再読み込みが来ないので、"*; b.example.test" のような値では
            // 「一致しえない項目がある」という別の事実が永久に失われる。
            var failures = new List<Exception>();

            // 値が変わったか、前回 1 本目を出せていなければ、1 本目を出す
            if (!sameValue || _permissiveFailed)
            {
                // 「絞ったつもりで全部通る」形を拾う(1 本目)
                _permissiveFailed = TryReport(() => ReportPermissiveValue(allowedHosts), failures);
            }

            // 値が変わったか、前回 2 本目を出せていなければ、2 本目を出す
            if (!sameValue || _deadEntryFailed)
            {
                // 「並べたつもりで一部が通らない」形を拾う(2 本目)
                _deadEntryFailed = TryReport(() => ReportNeverMatchingEntries(allowedHosts), failures);
            }

            // <b>値は成否によらず覚える。</b> 出せなかった側は上の旗が持ち越すので、
            // 「覚えないことで retry する」必要が無くなった（以前はそうしていたため、
            // 失敗が続くと成功したほうの警告まで毎回出し直されていた）。
            // <b>この代入の位置は不変条件ではない</b> ——retry を担っているのは旗なので、
            // 出す前へ動かしても挙動は<b>変わらない</b>。読み手が流れを追いやすいよう
            // 出し終えた後に置いてあるだけで、<b>守るべきは旗の側</b>
            _lastEvaluatedValue = allowedHosts;
            // 以降は「前回の値がある」状態になる
            _hasEvaluated = true;

            // 出せなかったものがあれば、呼び出し側（Program.cs の CheckAllowedHosts）へ伝える。
            // <b>握り潰さない</b>ぶんは向こうが記録する ——ここで黙ると、
            // 警告が出ていないのが「問題が無い」のか「出せなかった」のか区別できなくなる
            if (failures.Count > 0) throw new AggregateException(failures);
        }
    }

    /// <summary>
    /// 1 本分の警告を出し、失敗したらその例外を貯めて「出せなかった」と返す。
    /// </summary>
    /// <remarks>
    /// <b>2 本で同じ形を書き写さないために切り出してある。</b> 片方にだけ
    /// 持ち越しの旗を付け忘れる変更が通ると、その 1 本だけが retry されなくなる（§6 DRY）。
    /// </remarks>
    /// <param name="report">1 本分の警告を出す処理。</param>
    /// <param name="failures">失敗を貯める入れ物。</param>
    /// <returns>出せなかったなら <c>true</c>（次回に持ち越す）。</returns>
    private static bool TryReport(Action report, List<Exception> failures)
    {
        // 出力先が落ちていることがあるので、失敗しても呼び出し側の流れは止めない
        try
        {
            // 1 本分を出す
            report();
            // 出せたので持ち越さない
            return false;
        }
        catch (Exception ex)
        {
            // 握り潰さず貯めておく（上でまとめて投げ直す）
            failures.Add(ex);
            // 出せなかったので次回へ持ち越す
            return true;
        }
    }

    /// <summary>
    /// 値が「どの <c>Host</c> でも受け付ける」状態なら、原因を添えて警告する（1 本目）。
    /// </summary>
    /// <param name="allowedHosts"><c>AllowedHosts</c> の設定値。</param>
    private void ReportPermissiveValue(string? allowedHosts)
    {
        // <b>「絞れていない」だけでなく、その原因まで運用者へ渡す。</b>
        // 全許可になる経路は複数あり(1 件も残らない / ワイルドカード / 正規化できない綴り。
        // 正本は PermissiveReason の値そのもので、ここで数えて書くと原因を足したとき
        // この数字だけが古くなる)、以前はどれでも「'*' か '[::]' か '0.0.0.0' を消せ」と
        // 出していた ——値にワイルドカードが 1 つも無い綴り("0.0\t.0.0" のように途中へ
        // 制御文字が紛れた形)では、<b>存在しないものを探させる案内</b>になり、
        // しかも実際の症状(ASP.NET Core 10 では起動時に例外)とも噛み合わない
        var reason = AllowedHostsPolicy.ClassifyPermissive(allowedHosts);

        // 警告に値するかの判断も AllowedHostsPolicy に持たせる ——ここで
        // reason != NotPermissive と書くと規則の写しが 1 つ増え、「警告に値しない原因」を
        // 足したときに片方だけが古い判断のまま残る(IsPermissive の docstring が禁じている形)
        if (!AllowedHostsPolicy.WarrantsWarning(reason)) return;

        // 運用者が気づけるよう Warning レベルで通知する
        logger.LogWarning(
            PermissiveWarningMarker + " in the {Environment} environment " +
            "(current value: {AllowedHosts}). {Cause} " +
            "Set it to the real hostname(s) via the AllowedHosts setting or environment " +
            "variable (semicolon-separated) to prevent Host-header spoofing, especially " +
            "behind a reverse proxy (issue #64).",
            // 環境名を載せる。<b>こちらも生のままでは載せない</b> ——環境名は
            // ASPNETCORE_ENVIRONMENT 由来＝AllowedHosts とまったく同じ
            // 「運用者が設定する外部の文字列」で、同じテンプレート展開や
            // コピー & ペーストで行区切りが紛れうる(issue #258 / #263)
            AllowedHostsPolicy.DescribeValueForLog(environmentName),
            // 値を載せる ——"0.0.0.0" を書いた運用者が自分の設定だと気づけるように
            // (AllowedHosts は秘密情報ではなく、配備先のホスト名そのもの)。
            // <b>生のままでは載せない。</b> UnparsableEntry という分類がある時点でこの値には
            // 制御文字が入りうるので、行区切りが混ざると 1 本の警告がログ上は複数の
            // レコードに見える ——docs/security.md が案内する「警告が出ていないことの確認」が
            // 偽の継続行で破れ、ログの収集・解析がまさにその設定ミスのときに壊れる。
            // 可視化の規則は AllowedHostsPolicy に置く(2 本の警告で書き写さないため)
            AllowedHostsPolicy.DescribeValueForLog(allowedHosts),
            // その設定に合った原因の説明(直し方は原因によらず同じなので次の文で共通)
            AllowedHostsPolicy.PermissiveCauseMessage(reason));
    }

    /// <summary>
    /// どの <c>Host</c> とも一致しえない項目があれば、項目ごとの理由を添えて警告する（2 本目）。
    /// </summary>
    /// <param name="allowedHosts"><c>AllowedHosts</c> の設定値。</param>
    private void ReportNeverMatchingEntries(string? allowedHosts)
    {
        // 上の警告の<b>裏返し</b>を拾う。あちらは「絞ったつもりで全部通る」形しか見ないので、
        // 「並べたつもりで一部が通らない」形は素通りする ——踏みやすいのは区切りのうしろに
        // 空白を入れた複数指定 "a.example.test; b.example.test" で、一覧を書くときの自然な形。
        // フレームワークは項目をトリムしないため 2 件目はどの Host とも一致せず、実測では
        // 1 件目が 200・2 件目が 400 になる。つまり<b>サイトは生きたまま特定のホスト名だけが
        // 静かに落ちる</b>ので、監視にもヘルスチェックにも出ない。しかも IsPermissive は
        // 正しく false を返すため、docs/security.md が案内する「警告が出ていないことの確認」が
        // そのまま誤った安心になる。
        // <b>名指しする項目と直し方は 1 本の呼び出しで受け取る。</b> 別々に呼ぶと、同じ値を
        // 2 度割って同じ正規化を 2 周するうえ、両者が同じ項目を見ていることを保証するものが
        // 無くなる(判定の条件を片方にだけ足す変更が通ってしまう)
        var (neverMatching, deletionOutcome) =
            AllowedHostsPolicy.InspectNeverMatchingEntries(allowedHosts);

        // 一致しえない項目が 1 つも無ければ、知らせることは無い
        if (neverMatching.Count == 0) return;

        // <b>直し方の案内は、消したときに何が起きるかで変える。</b> 死んだ項目を消したあと、
        // 残る一覧がどの Host でも受け付ける状態になるなら「消す」は直し方ではない
        // (400 が止まるので直ったように見えるが、実際は issue #64 へ移るだけ)
        var howToFix = AllowedHostsPolicy.DeadEntryFixAdvice(deletionOutcome);

        // 上の警告とは原因も対処も違うので、別のメッセージとして出す
        // (同じ文面にまとめると「全許可」と「一部だけ全拒否」を取り違える)。
        // <b>理由は項目ごとに添える（1 文にまとめない）。</b> 一致しえない理由は 1 つではなく、
        // 混在した一覧で 1 つの文面しか出せないと<b>どの項目がなぜ落ちているか</b>を追えない。
        // しかも文面を 1 つに決め打つと、理由を足した瞬間にその文が<b>名指しした項目について
        // 事実と違うこと</b>を言い出す（実際この行は「これらの項目は前後に空白が残っている」と
        // 断定していた。issue #256）
        logger.LogWarning(
            "AllowedHosts contains {Count} " + NeverMatchingEntriesWarningMarker + " " +
            "in the {Environment} environment: {NeverMatchingEntries}. {HowToFix} (issue #64).",
            // 何件あるかを先に出す ——値が長いときでも件数だけは読める
            neverMatching.Count,
            // どの環境の話かを添える(可視化を通す理由も上の警告と同じ)
            AllowedHostsPolicy.DescribeValueForLog(environmentName),
            // 死んでいる項目を "[ ]" で囲んで並べる ——空白は目で見えないので、
            // 囲まないと「なぜこれが一致しないのか」が運用者に伝わらない
            AllowedHostsPolicy.DescribeEntriesForLog(neverMatching),
            // その設定に合った直し方(消してよいかどうかで文面が変わる)
            howToFix);
    }
}
