Imports System.IO
Imports System.Text

''' <summary>
''' --selftest: 実アプリは起動・終了せず、モックで意図した出力を検証する。
''' </summary>
Public Module SelfTestRunner

    Private _passed As Integer
    Private _failed As Integer
    Private ReadOnly _lines As New List(Of String)()

    Private Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _passed += 1
            _lines.Add($"[OK] {name}")
        Else
            _failed += 1
            _lines.Add($"[NG] {name} {detail}")
        End If
    End Sub

    Private Sub CheckEq(Of T)(name As String, expected As T, actual As T)
        Check(name, EqualityComparer(Of T).Default.Equals(expected, actual),
              $"(期待: {expected} / 実際: {actual})")
    End Sub

    ''' <summary>実プロセスを触らないモック。</summary>
    Private Class MockRunner
        Implements IProcessRunner
        Public StartedPaths As New List(Of String)()
        Public ClosedPids As New List(Of Integer)()
        Public KilledPids As New List(Of Integer)()
        Public Running As New Dictionary(Of Integer, String)()
        Public FailStartPaths As New HashSet(Of String)()
        Public GracefulFailPids As New HashSet(Of Integer)()
        Public GracefulNoExitPids As New HashSet(Of Integer)()
        Public StartExitsImmediatelyPaths As New HashSet(Of String)()
        Private _nextPid As Integer = 1000

        Public Function Start(entry As LaunchEntry) As Integer Implements IProcessRunner.Start
            If FailStartPaths.Contains(entry.ExePath) Then
                Throw New InvalidOperationException("モック起動失敗")
            End If
            _nextPid += 1
            StartedPaths.Add(entry.ExePath)
            If Not StartExitsImmediatelyPaths.Contains(entry.ExePath) Then
                Running(_nextPid) = entry.ExePath
            End If
            Return _nextPid
        End Function

        Public Function IsRunning(pid As Integer) As Boolean Implements IProcessRunner.IsRunning
            Return Running.ContainsKey(pid)
        End Function

        Public Function CloseGracefully(pid As Integer) As Boolean Implements IProcessRunner.CloseGracefully
            If GracefulFailPids.Contains(pid) Then Return False
            If GracefulNoExitPids.Contains(pid) Then
                ClosedPids.Add(pid)
                Return True
            End If
            If Not Running.ContainsKey(pid) Then Return False
            Running.Remove(pid)
            ClosedPids.Add(pid)
            Return True
        End Function

        Public Function ForceKill(pid As Integer) As Boolean Implements IProcessRunner.ForceKill
            If Not Running.ContainsKey(pid) Then Return False
            Running.Remove(pid)
            KilledPids.Add(pid)
            Return True
        End Function

        Public Function FindByExePath(exePath As String) As List(Of Integer) Implements IProcessRunner.FindByExePath
            Dim result As New List(Of Integer)()
            For Each kv In Running
                If String.Equals(kv.Value, LaunchEntry.NormalizePath(exePath),
                                 StringComparison.OrdinalIgnoreCase) Then
                    result.Add(kv.Key)
                End If
            Next
            Return result
        End Function
    End Class

    Private Function SampleSet() As LaunchSet
        Dim s As New LaunchSet With {.Name = "配信セット"}
        s.Entries.Add(New LaunchEntry With {.Id = "a", .Name = "OBS Studio",
            .ExePath = "C:\Tools\OBS\obs64.exe", .DelaySeconds = 0, .Enabled = True})
        s.Entries.Add(New LaunchEntry With {.Id = "b", .Name = "読み上げ",
            .ExePath = "C:\Tools\Yomiage\yomiage.exe", .DelaySeconds = 3, .Enabled = True})
        s.Entries.Add(New LaunchEntry With {.Id = "c", .Name = "Discord",
            .ExePath = "C:\Tools\Discord\Discord.exe", .DelaySeconds = 2, .Enabled = True})
        s.Entries.Add(New LaunchEntry With {.Id = "d", .Name = "無効ソフト",
            .ExePath = "C:\Tools\Off\off.exe", .DelaySeconds = 5, .Enabled = False})
        Return s
    End Function

    Public Function Run(outputDir As String) As Integer
        _passed = 0 : _failed = 0 : _lines.Clear()
        Directory.CreateDirectory(outputDir)

        ' --- Edition ---
        Check("無料版である", EditionGate.Current = Edition.Free AndAlso Not EditionGate.IsPro)
        Check("無料版は起動・終了セット可", EditionGate.CanLaunchSet AndAlso EditionGate.CanCloseSet)
        Check("無料版はプロファイル不可", Not EditionGate.CanUseProfiles)
        Check("無料版は告知文生成不可", Not EditionGate.CanGenerateAnnouncement)
        Check("無料版はタイマー不可", Not EditionGate.CanUseTimerLaunch)

        ' --- モデル・検証 ---
        CheckEq("パスの引用符除去", "C:\Tools\a.exe",
                LaunchEntry.NormalizePath("""C:\Tools\a.exe"""))
        CheckEq("パス前後空白除去", "C:\Tools\a.exe",
                LaunchEntry.NormalizePath("  C:\Tools\a.exe  "))
        CheckEq("プロセス名", "obs64",
                New LaunchEntry With {.ExePath = "C:\Tools\OBS\obs64.exe"}.ProcessName())
        Check("正常エントリはエラーなし",
              EntryValidator.ValidateEntry(SampleSet().Entries(0)).Count = 0)
        Check("名前なしはエラー",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "", .ExePath = "C:\Tools\a.exe"}).Count >= 1)
        Check("パスなしはエラー",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "x", .ExePath = ""}).Count >= 1)
        Check("txtは実行ファイルとしてエラー",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "x", .ExePath = "C:\Tools\a.txt"}).Count >= 1)
        Check("batは許可",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "x", .ExePath = "C:\Tools\a.bat"}).Count = 0)
        Check("lnkは許可",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "x", .ExePath = "C:\Tools\a.lnk"}).Count = 0)
        Check("待機601秒はエラー",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "x", .ExePath = "C:\Tools\a.exe", .DelaySeconds = 601}).Count >= 1)
        Check("待機-1秒はエラー",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "x", .ExePath = "C:\Tools\a.exe", .DelaySeconds = -1}).Count >= 1)
        Check("待機600秒は許可",
              EntryValidator.ValidateEntry(New LaunchEntry With {
                  .Name = "x", .ExePath = "C:\Tools\a.exe", .DelaySeconds = 600}).Count = 0)

        Dim dupSet = SampleSet()
        dupSet.Entries.Add(New LaunchEntry With {.Id = "e", .Name = "OBS Studio",
            .ExePath = "C:\Tools\Other\other.exe"})
        Check("名前重複を検出",
              EntryValidator.ValidateSet(dupSet).Any(Function(m) m.Contains("重複")))
        Dim dupPath = SampleSet()
        dupPath.Entries.Add(New LaunchEntry With {.Id = "e", .Name = "別名",
            .ExePath = "C:\Tools\OBS\obs64.exe"})
        Check("パス+引数重複を検出",
              EntryValidator.ValidateSet(dupPath).Any(Function(m) m.Contains("重複")))
        Dim samePathDiffArgs = SampleSet()
        samePathDiffArgs.Entries.Add(New LaunchEntry With {.Id = "e", .Name = "OBS別プロファイル",
            .ExePath = "C:\Tools\OBS\obs64.exe", .Arguments = "--profile Sub"})
        Check("同パスでも引数が違えば重複でない",
              Not EntryValidator.ValidateSet(samePathDiffArgs).Any(Function(m) m.Contains("重複")))
        Check("正常セットはエラーなし",
              EntryValidator.ValidateSet(SampleSet()).Count = 0)

        ' Cloneの独立性
        Dim original = SampleSet()
        Dim cloned = original.Clone()
        cloned.Entries(0).Name = "変更"
        CheckEq("Cloneは元に影響しない", "OBS Studio", original.Entries(0).Name)

        ' --- 計画 ---
        Dim plan = LaunchPlanner.BuildLaunchPlan(SampleSet())
        CheckEq("起動計画は有効3件", 3, plan.Count)
        CheckEq("起動順1", "OBS Studio", plan(0).Entry.Name)
        CheckEq("起動順2", "読み上げ", plan(1).Entry.Name)
        CheckEq("起動順3", "Discord", plan(2).Entry.Name)
        CheckEq("累計待機0秒", 0, plan(0).CumulativeDelaySeconds)
        CheckEq("累計待機3秒", 3, plan(1).CumulativeDelaySeconds)
        CheckEq("累計待機5秒", 5, plan(2).CumulativeDelaySeconds)
        CheckEq("総待機見積", 5, LaunchPlanner.EstimateTotalDelaySeconds(SampleSet()))
        CheckEq("空セットの計画", 0, LaunchPlanner.BuildLaunchPlan(New LaunchSet()).Count)

        Dim closePlan = LaunchPlanner.BuildClosePlan(SampleSet(), {"a", "c"})
        CheckEq("終了計画は起動した2件だけ", 2, closePlan.Count)
        CheckEq("終了は逆順1", "Discord", closePlan(0).Name)
        CheckEq("終了は逆順2", "OBS Studio", closePlan(1).Name)
        CheckEq("未起動なら終了計画なし", 0,
                LaunchPlanner.BuildClosePlan(SampleSet(), New String() {}).Count)
        Dim regPlan = LaunchPlanner.BuildRegisteredClosePlan(SampleSet())
        CheckEq("登録終了計画は有効3件逆順", "Discord", regPlan(0).Name)
        CheckEq("登録終了計画の最後", "OBS Studio", regPlan(2).Name)

        ' --- 実行(モック) ---
        Dim mock As New MockRunner()
        Dim session As New LaunchedSession()
        Dim delays As New List(Of Integer)()
        Dim logs As New List(Of String)()
        Dim launchResult = LaunchExecutor.ExecuteLaunch(
            SampleSet(), mock, session, True,
            Sub(sec) delays.Add(sec), Sub(m) logs.Add(m))
        CheckEq("モック起動3件", 3, launchResult.Started.Count)
        CheckEq("モック失敗0件", 0, launchResult.Failed.Count)
        CheckEq("待機は3秒と2秒", "3,2", String.Join(",", delays))
        CheckEq("起動順序は登録順",
                "C:\Tools\OBS\obs64.exe|C:\Tools\Yomiage\yomiage.exe|C:\Tools\Discord\Discord.exe",
                String.Join("|", mock.StartedPaths))
        CheckEq("セッションに3件記録", 3, session.Count)

        ' すでに起動中はスキップし、終了対象に入れない
        Dim mock2 As New MockRunner()
        mock2.Running(555) = "C:\Tools\OBS\obs64.exe"
        Dim session2 As New LaunchedSession()
        Dim r2 = LaunchExecutor.ExecuteLaunch(SampleSet(), mock2, session2, True,
                                              Nothing, Nothing)
        CheckEq("起動中OBSはスキップ", 1, r2.SkippedAlreadyRunning.Count)
        CheckEq("スキップ分はセッションに入らない", 2, session2.Count)
        Check("既存PID555は終了対象でない",
              Not session2.LaunchedIds().Contains("a"))

        ' 起動失敗しても他は続ける
        Dim mock3 As New MockRunner()
        mock3.FailStartPaths.Add("C:\Tools\Yomiage\yomiage.exe")
        Dim session3 As New LaunchedSession()
        Dim r3 = LaunchExecutor.ExecuteLaunch(SampleSet(), mock3, session3, False,
                                              Nothing, Nothing)
        CheckEq("失敗1件でも他2件起動", 2, r3.Started.Count)
        CheckEq("失敗は1件記録", 1, r3.Failed.Count)

        ' 自分が起動したものだけ閉じる(逆順)
        Dim closeResult = LaunchExecutor.ExecuteCloseLaunched(
            SampleSet(), mock, session, False, False, Nothing)
        CheckEq("通常終了3件", 3, closeResult.Closed.Count)
        CheckEq("終了後はセッション空", 0, session.Count)
        CheckEq("モック側も全終了", 0, mock.Running.Count)

        ' 通常終了できないものは、確認なし強制終了では閉じない
        Dim mock4 As New MockRunner()
        Dim session4 As New LaunchedSession()
        LaunchExecutor.ExecuteLaunch(SampleSet(), mock4, session4, False, Nothing, Nothing)
        Dim stubbornPid As Integer
        session4.TryGetPid("a", stubbornPid)
        mock4.GracefulFailPids.Add(stubbornPid)
        Dim refused = LaunchExecutor.ExecuteCloseLaunched(
            SampleSet(), mock4, session4, True, False, Nothing)
        Check("確認なし強制終了は拒否", refused.RefusedNoConfirmation)
        CheckEq("拒否時は1件も閉じない", 3, mock4.Running.Count)
        Dim gracefulOnly = LaunchExecutor.ExecuteCloseLaunched(
            SampleSet(), mock4, session4, False, False, Nothing)
        CheckEq("通常終了で2件閉じる", 2, gracefulOnly.Closed.Count)
        CheckEq("閉じられない1件は失敗記録", 1, gracefulOnly.Failed.Count)
        Dim forced = LaunchExecutor.ExecuteCloseLaunched(
            SampleSet(), mock4, session4, True, True, Nothing)
        CheckEq("確認あり強制終了で閉じる", 1, forced.ForceKilled.Count)
        CheckEq("強制終了後は残りなし", 0, mock4.Running.Count)

        ' 登録パスと一致するものだけ閉じる(同名別パスは対象外)
        Dim mock5 As New MockRunner()
        mock5.Running(701) = "C:\Tools\OBS\obs64.exe"
        mock5.Running(702) = "C:\Other\obs64.exe"
        mock5.Running(703) = "C:\Tools\Discord\Discord.exe"
        Dim regResult = LaunchExecutor.ExecuteCloseRegistered(
            SampleSet(), mock5, False, False, Nothing)
        CheckEq("登録一致の2件だけ終了", 2, regResult.Closed.Count)
        Check("同名別パスは残る", mock5.Running.ContainsKey(702))
        CheckEq("残りは同名別パスのみ", 1, mock5.Running.Count)

        ' セッションの掃除
        Dim mock6 As New MockRunner()
        Dim session6 As New LaunchedSession()
        session6.Register("a", 801)
        session6.Register("b", 802)
        mock6.Running(802) = "C:\Tools\Yomiage\yomiage.exe"
        CheckEq("終了済み記録を1件掃除", 1, session6.PruneExited(mock6))
        CheckEq("掃除後は1件", 1, session6.Count)

        ' --- 起動状態表示と二重起動・起動失敗の検知 ---
        Dim mockS As New MockRunner()
        Dim sessionS As New LaunchedSession()
        mockS.Running(1101) = "C:\Tools\OBS\obs64.exe"
        sessionS.Register("a", 1101)
        mockS.Running(1102) = "C:\Tools\Discord\Discord.exe"
        mockS.Running(1103) = "C:\Tools\Discord\Discord.exe"
        Dim statuses = EntryStatusChecker.CheckAll(
            SampleSet(), mockS, sessionS, {"b"})
        CheckEq("状態: 自アプリ起動は起動中", EntryRunState.RunningByApp, statuses(0).State)
        Check("状態: ランプ表示", statuses(0).LampText.Contains("起動中"))
        Check("状態: 一覧表示にPID", statuses(0).DisplayText.Contains("1101"))
        CheckEq("状態: 失敗記録は起動失敗", EntryRunState.LaunchFailed, statuses(1).State)
        CheckEq("状態: 同パス2件は二重起動", EntryRunState.DuplicateRunning, statuses(2).State)
        CheckEq("状態: 無効は無効", EntryRunState.Disabled, statuses(3).State)
        CheckEq("状態: 警告は二重と失敗の2件", 2,
                EntryStatusChecker.WarningMessages(statuses).Count)
        Check("状態: 概要に二重起動", EntryStatusChecker.SummaryText(statuses).Contains("二重起動 1件"))
        Dim mockS2 As New MockRunner()
        mockS2.Running(1201) = "C:\Other\obs64.exe"
        Dim statusOther = EntryStatusChecker.CheckAll(
            SampleSet(), mockS2, New LaunchedSession(), Nothing)
        CheckEq("状態: 同名別パスは未起動", EntryRunState.NotRunning, statusOther(0).State)
        mockS2.Running(1202) = "C:\Tools\OBS\obs64.exe"
        Dim statusExisting = EntryStatusChecker.CheckAll(
            SampleSet(), mockS2, New LaunchedSession(), Nothing)
        CheckEq("状態: 既存起動を区別", EntryRunState.RunningExisting, statusExisting(0).State)

        ' スキップ無効で重ねて起動したら二重起動警告
        Dim mockD As New MockRunner()
        mockD.Running(1301) = "C:\Tools\OBS\obs64.exe"
        Dim rD = LaunchExecutor.ExecuteLaunch(
            SampleSet(), mockD, New LaunchedSession(), False, Nothing, Nothing)
        CheckEq("二重起動警告1件", 1, rD.DoubleLaunchWarnings.Count)
        CheckEq("二重起動警告の名前", "OBS Studio", rD.DoubleLaunchWarnings(0))

        ' 起動失敗IDと起動直後未確認
        Dim mockF As New MockRunner()
        mockF.FailStartPaths.Add("C:\Tools\Yomiage\yomiage.exe")
        mockF.StartExitsImmediatelyPaths.Add("C:\Tools\Discord\Discord.exe")
        Dim rF = LaunchExecutor.ExecuteLaunch(
            SampleSet(), mockF, New LaunchedSession(), False, Nothing, Nothing)
        Check("失敗IDを記録", rF.FailedIds.Contains("b"))
        CheckEq("起動直後未確認1件", 1, rF.Unconfirmed.Count)

        ' --- 安全な一括終了プレビューと誤終了防止 ---
        Dim mockP As New MockRunner()
        mockP.Running(1401) = "C:\Tools\OBS\obs64.exe"
        mockP.Running(1402) = "C:\Tools\Discord\Discord.exe"
        mockP.Running(1403) = "C:\Tools\Off\off.exe"
        Dim optsP As New CloseOptions With {.OwnPid = 1402, .GracefulWaitSeconds = 0}
        Dim previewP = ClosePreviewBuilder.BuildRegistered(SampleSet(), mockP, optsP)
        CheckEq("プレビュー対象は自アプリ除外で1件", 1, previewP.Targets.Count)
        CheckEq("プレビュー対象PID", 1401, previewP.Targets(0).Pid)
        Check("プレビューに無効の対象外理由",
              previewP.ExcludedReasons.Any(Function(r) r.Contains("無効")))
        Check("プレビューに自アプリの対象外理由",
              previewP.ExcludedReasons.Any(Function(r) r.Contains("自アプリ")))
        Check("確認文に対象PIDと通常終了",
              previewP.ConfirmationText(False).Contains("1401") AndAlso
              previewP.ConfirmationText(False).Contains("通常終了"))
        Check("強制確認文に通常終了優先",
              previewP.ConfirmationText(True).Contains("まず通常終了"))
        ' 確認後に増えたプロセスはプレビュー実行の対象にならない
        mockP.Running(1404) = "C:\Tools\OBS\obs64.exe"
        Dim rP = LaunchExecutor.ExecuteClosePreview(
            previewP, mockP, Nothing, False, False, optsP, Nothing)
        CheckEq("プレビュー分だけ終了", 1, rP.Closed.Count)
        Check("確認後に増えたPIDは残る", mockP.Running.ContainsKey(1404))
        Check("自アプリPIDは残る", mockP.Running.ContainsKey(1402))

        ' 同じPIDが複数登録に一致しても1回だけ対象にする
        Dim dupPidSet As New LaunchSet With {.Name = "重複PID"}
        dupPidSet.Entries.Add(New LaunchEntry With {.Id = "x1", .Name = "A",
            .ExePath = "C:\Tools\OBS\obs64.exe", .Enabled = True})
        dupPidSet.Entries.Add(New LaunchEntry With {.Id = "x2", .Name = "B",
            .ExePath = "C:\Tools\OBS\obs64.exe", .Arguments = "--sub", .Enabled = True})
        Dim mockDup As New MockRunner()
        mockDup.Running(1501) = "C:\Tools\OBS\obs64.exe"
        Dim previewDup = ClosePreviewBuilder.BuildRegistered(
            dupPidSet, mockDup, New CloseOptions With {.OwnPid = 9999})
        CheckEq("同一PIDは1件だけ", 1, previewDup.Targets.Count)
        Check("同一PIDの重複除外理由",
              previewDup.ExcludedReasons.Any(Function(r) r.Contains("重複除外")))

        ' 通常終了を依頼しても閉じない場合は待ってから失敗/強制終了
        Dim mockW As New MockRunner()
        Dim sessionW As New LaunchedSession()
        LaunchExecutor.ExecuteLaunch(SampleSet(), mockW, sessionW, False, Nothing, Nothing)
        Dim pidW As Integer
        sessionW.TryGetPid("a", pidW)
        mockW.GracefulNoExitPids.Add(pidW)
        Dim waits As New List(Of Integer)()
        Dim optsW As New CloseOptions With {
            .GracefulWaitSeconds = 2, .PollMilliseconds = 500,
            .WaitAction = Sub(ms) waits.Add(ms)}
        Dim rW = LaunchExecutor.ExecuteCloseLaunched(
            SampleSet(), mockW, sessionW, False, False, optsW, Nothing)
        CheckEq("待っても閉じない1件は失敗", 1, rW.Failed.Count)
        CheckEq("通常終了で閉じた2件", 2, rW.Closed.Count)
        CheckEq("待ち時間は合計2000ms", 2000, waits.Sum())
        Check("閉じないものは強制終了されない", mockW.Running.ContainsKey(pidW))
        Dim rW2 = LaunchExecutor.ExecuteCloseLaunched(
            SampleSet(), mockW, sessionW, True, True, optsW, Nothing)
        CheckEq("確認ありなら待った後に強制終了", 1, rW2.ForceKilled.Count)
        CheckEq("強制終了後は残りなし", 0, mockW.Running.Count)

        ' --- 設定の往復 ---
        Dim settingsPath = Path.Combine(outputDir, "sample_settings.json")
        Dim settings As New AppSettings With {
            .CurrentSet = SampleSet(), .SkipAlreadyRunning = False}
        SettingsStore.SaveSettings(settingsPath, settings)
        Dim loaded = SettingsStore.LoadSettings(settingsPath)
        CheckEq("設定往復: セット名", "配信セット", loaded.CurrentSet.Name)
        CheckEq("設定往復: 件数", 4, loaded.CurrentSet.Entries.Count)
        CheckEq("設定往復: 2件目の待機", 3, loaded.CurrentSet.Entries(1).DelaySeconds)
        CheckEq("設定往復: スキップ設定", False, loaded.SkipAlreadyRunning)
        CheckEq("設定往復: ID保持", "c", loaded.CurrentSet.Entries(2).Id)

        Dim brokenPath = Path.Combine(outputDir, "broken.json")
        File.WriteAllText(brokenPath, "{壊れたJSON", Encoding.UTF8)
        Dim brokenLoaded = SettingsStore.LoadSettings(brokenPath)
        Check("壊れた設定は既定に戻る", brokenLoaded IsNot Nothing AndAlso
              brokenLoaded.CurrentSet.Entries.Count = 0)
        Check("無い設定ファイルは既定",
              SettingsStore.LoadSettings(Path.Combine(outputDir, "none.json")) IsNot Nothing)

        ' サンプル出力(架空のパス)
        Dim sampleText = File.ReadAllText(settingsPath, Encoding.UTF8)
        Check("サンプルにOBS登録を含む", sampleText.Contains("OBS Studio"))
        Check("サンプルは架空パス", sampleText.Contains("C:\\Tools\\OBS"))

        _lines.Add($"合計: {_passed + _failed}件 / 合格 {_passed}件 / 不合格 {_failed}件")
        File.WriteAllLines(Path.Combine(outputDir, "selftest-report.txt"),
                           _lines, New UTF8Encoding(False))
        Console.WriteLine(String.Join(vbLf, _lines))
        Return If(_failed = 0, 0, 1)
    End Function
End Module
