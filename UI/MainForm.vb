Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' メイン画面(無料版)。有料版はこの画面を継承し、拡張パネルに
''' プロファイル切替・告知文生成・タイマーを追加する。
''' </summary>
Public Class MainForm
    Inherits Form

    Protected _settings As AppSettings
    Protected ReadOnly _session As New LaunchedSession()
    Protected ReadOnly _runner As IProcessRunner = New RealProcessRunner()

    Protected lstEntries As New ListBox()
    Protected txtName As New TextBox()
    Protected txtPath As New TextBox()
    Protected txtArgs As New TextBox()
    Protected txtWorkDir As New TextBox()
    Protected numDelay As New NumericUpDown()
    Protected chkEnabled As New CheckBox()
    Protected chkSkipRunning As New CheckBox()
    Protected txtLog As New TextBox()
    Protected lblStatus As New Label()
    Protected extensionPanel As New Panel()
    Protected btnLaunch As New Button()
    Protected btnCloseLaunched As New Button()

    Private _loadingDetail As Boolean = False
    Private ReadOnly _failedIds As New HashSet(Of String)()
    Private _statuses As New List(Of EntryStatus)()
    Private ReadOnly _statusTimer As New System.Windows.Forms.Timer With {.Interval = 5000}
    Private _busy As Boolean = False

    ''' <summary>一覧の1行(登録+起動状態ランプ)。</summary>
    Protected Class EntryListItem
        Public Property Entry As LaunchEntry
        Public Property Status As EntryStatus
        Public Overrides Function ToString() As String
            If Status IsNot Nothing Then Return Status.DisplayText
            Return Entry.ToString()
        End Function
    End Class

    Public Sub New()
        Text = $"配信準備ランチャー ({EditionGate.DisplayName})"
        Width = 980
        Height = 760
        MinimumSize = New Drawing.Size(860, 620)
        StartPosition = FormStartPosition.CenterScreen
        Font = New Drawing.Font("Yu Gothic UI", 10.0F)

        _settings = LoadSettingsData()
        BuildLayout()
        OnExtensionReady()
        RefreshEntryList(0)
        AddHandler _statusTimer.Tick, Sub(sender, e) RefreshStatuses()
        _statusTimer.Start()
        chkSkipRunning.Checked = _settings.SkipAlreadyRunning
        LogLine($"配信準備ランチャー ({EditionGate.DisplayName}) を起動しました。")
        If Not EditionGate.IsPro Then
            LogLine("有料版では複数プロファイル切替、配信開始時の告知文生成(Discord/X)、タイマー起動が使えます。")
        End If
    End Sub

    ' ---- 有料版が差し替える部分 ----
    Protected Overridable Function LoadSettingsData() As AppSettings
        Return SettingsStore.LoadSettings(SettingsStore.DefaultSettingsPath())
    End Function

    Protected Overridable Sub SaveSettingsData()
        _settings.SkipAlreadyRunning = chkSkipRunning.Checked
        SettingsStore.SaveSettings(SettingsStore.DefaultSettingsPath(), _settings)
    End Sub

    Protected Overridable Sub OnExtensionReady()
        extensionPanel.Visible = False
        extensionPanel.Height = 0
    End Sub

    ''' <summary>まとめて起動が終わったあとの追加処理(有料版の告知文生成など)。</summary>
    Protected Overridable Sub AfterLaunch(result As LaunchResult)
    End Sub

    Protected Sub SetExtensionHeight(height As Integer)
        extensionPanel.Visible = height > 0
        extensionPanel.Height = height
    End Sub

    ' ---- レイアウト ----
    Private Sub BuildLayout()
        Dim root As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5}
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 55))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 45))

        extensionPanel.Dock = DockStyle.Fill
        root.Controls.Add(extensionPanel, 0, 0)

        ' 一覧 + 詳細
        Dim split As New SplitContainer With {
            .Dock = DockStyle.Fill, .Orientation = Orientation.Vertical,
            .SplitterDistance = 460}
        lstEntries.Dock = DockStyle.Fill
        AddHandler lstEntries.SelectedIndexChanged, AddressOf OnSelectionChanged
        split.Panel1.Controls.Add(lstEntries)

        Dim detail As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 3, .RowCount = 7,
            .Padding = New Padding(8)}
        detail.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 110))
        detail.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        detail.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 90))
        AddDetailRow(detail, 0, "名前", txtName, Nothing)
        Dim btnBrowse As New Button With {.Text = "参照...", .Dock = DockStyle.Fill}
        AddHandler btnBrowse.Click, AddressOf OnBrowseExe
        AddDetailRow(detail, 1, "実行ファイル", txtPath, btnBrowse)
        AddDetailRow(detail, 2, "引数", txtArgs, Nothing)
        Dim btnBrowseDir As New Button With {.Text = "参照...", .Dock = DockStyle.Fill}
        AddHandler btnBrowseDir.Click, AddressOf OnBrowseDir
        AddDetailRow(detail, 3, "作業フォルダ", txtWorkDir, btnBrowseDir)
        numDelay.Minimum = 0
        numDelay.Maximum = EntryValidator.MaxDelaySeconds
        numDelay.Width = 90
        AddDetailRow(detail, 4, "起動前待機(秒)", numDelay, Nothing)
        chkEnabled.Text = "有効(まとめて起動・終了の対象にする)"
        chkEnabled.AutoSize = True
        detail.Controls.Add(chkEnabled, 1, 5)
        Dim btnApply As New Button With {.Text = "入力を反映", .Dock = DockStyle.Fill}
        AddHandler btnApply.Click, Sub(s, e) ApplyDetail()
        detail.Controls.Add(btnApply, 1, 6)
        split.Panel2.Controls.Add(detail)
        root.Controls.Add(split, 0, 1)

        ' 編集ボタン列
        Dim editBar As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(4)}
        editBar.Controls.Add(MakeButton("ソフトを追加...", AddressOf OnAddFromFile))
        editBar.Controls.Add(MakeButton("空の登録を追加", AddressOf OnAddBlank))
        editBar.Controls.Add(MakeButton("複製", AddressOf OnDuplicate))
        editBar.Controls.Add(MakeButton("削除", AddressOf OnDelete))
        editBar.Controls.Add(MakeButton("上へ", Sub(s, e) MoveSelected(-1)))
        editBar.Controls.Add(MakeButton("下へ", Sub(s, e) MoveSelected(1)))
        chkSkipRunning.Text = "すでに起動中のソフトはスキップする"
        chkSkipRunning.AutoSize = True
        chkSkipRunning.Margin = New Padding(16, 6, 0, 0)
        editBar.Controls.Add(chkSkipRunning)
        editBar.Controls.Add(MakeButton("起動状態を更新",
            Sub(sender, e) RefreshStatuses()))
        root.Controls.Add(editBar, 0, 2)

        ' 実行ボタン列
        Dim runBar As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(4)}
        btnLaunch.Text = "まとめて起動!"
        btnLaunch.Width = 170
        btnLaunch.Height = 40
        btnLaunch.Font = New Drawing.Font("Yu Gothic UI", 12.0F, Drawing.FontStyle.Bold)
        AddHandler btnLaunch.Click, AddressOf OnLaunchAll
        runBar.Controls.Add(btnLaunch)
        btnCloseLaunched.Text = "起動したものをまとめて終了"
        btnCloseLaunched.Width = 240
        btnCloseLaunched.Height = 40
        AddHandler btnCloseLaunched.Click, Sub(s, e) CloseLaunched(False)
        runBar.Controls.Add(btnCloseLaunched)
        Dim btnCloseRegistered = MakeButton("登録ソフトをまとめて終了(確認あり)",
            Sub(s, e) CloseRegistered(False))
        btnCloseRegistered.Height = 40
        runBar.Controls.Add(btnCloseRegistered)
        Dim btnForce = MakeButton("強制終了(確認あり)", AddressOf OnForceClose)
        btnForce.Height = 40
        runBar.Controls.Add(btnForce)
        Dim btnSave = MakeButton("設定を保存", Sub(s, e) SaveAll())
        btnSave.Height = 40
        runBar.Controls.Add(btnSave)
        lblStatus.AutoSize = True
        lblStatus.Margin = New Padding(16, 12, 0, 0)
        runBar.Controls.Add(lblStatus)
        root.Controls.Add(runBar, 0, 3)

        txtLog.Multiline = True
        txtLog.ReadOnly = True
        txtLog.ScrollBars = ScrollBars.Vertical
        txtLog.Dock = DockStyle.Fill
        root.Controls.Add(txtLog, 0, 4)

        Controls.Add(root)
    End Sub

    Private Sub AddDetailRow(table As TableLayoutPanel, row As Integer, label As String,
                             control As Control, side As Control)
        Dim lbl As New Label With {.Text = label, .AutoSize = True,
            .Anchor = AnchorStyles.Left, .Margin = New Padding(0, 6, 0, 0)}
        table.Controls.Add(lbl, 0, row)
        control.Dock = If(TypeOf control Is NumericUpDown, DockStyle.Left, DockStyle.Fill)
        table.Controls.Add(control, 1, row)
        If side IsNot Nothing Then table.Controls.Add(side, 2, row)
    End Sub

    Protected Function MakeButton(text As String, handler As EventHandler) As Button
        Dim btn As New Button With {.Text = text, .AutoSize = True,
            .Height = 32, .Margin = New Padding(2)}
        AddHandler btn.Click, handler
        Return btn
    End Function

    ' ---- 一覧・詳細 ----
    Protected Function CurrentSet() As LaunchSet
        Return _settings.CurrentSet
    End Function

    ''' <summary>アプリごとの起動状態(ランプ)を再判定して一覧へ反映する。</summary>
    Protected Sub RefreshStatuses()
        If _busy Then Return
        Dim idx = lstEntries.SelectedIndex
        _statuses = EntryStatusChecker.CheckAll(
            CurrentSet(), _runner, _session, _failedIds)
        lstEntries.BeginUpdate()
        lstEntries.Items.Clear()
        For Each status In _statuses
            lstEntries.Items.Add(New EntryListItem With {
                .Entry = status.Entry, .Status = status})
        Next
        lstEntries.EndUpdate()
        If lstEntries.Items.Count > 0 AndAlso idx >= 0 Then
            lstEntries.SelectedIndex = Math.Min(idx, lstEntries.Items.Count - 1)
        End If
        UpdateStatus()
    End Sub

    Protected Function CurrentStatuses() As List(Of EntryStatus)
        Return _statuses
    End Function

    Protected Sub RefreshEntryList(selectIndex As Integer)
        _statuses = EntryStatusChecker.CheckAll(
            CurrentSet(), _runner, _session, _failedIds)
        lstEntries.BeginUpdate()
        lstEntries.Items.Clear()
        For Each status In _statuses
            lstEntries.Items.Add(New EntryListItem With {
                .Entry = status.Entry, .Status = status})
        Next
        lstEntries.EndUpdate()
        If lstEntries.Items.Count > 0 Then
            lstEntries.SelectedIndex = Math.Max(0, Math.Min(selectIndex, lstEntries.Items.Count - 1))
        Else
            LoadDetail(Nothing)
        End If
        UpdateStatus()
    End Sub

    Protected Sub UpdateStatus()
        Dim enabledCount = CurrentSet().EnabledEntries().Count
        lblStatus.Text = $"登録 {CurrentSet().Entries.Count}件 / 有効 {enabledCount}件 / " &
                         EntryStatusChecker.SummaryText(_statuses)
    End Sub

    Protected Function SelectedEntry() As LaunchEntry
        Dim item = TryCast(lstEntries.SelectedItem, EntryListItem)
        If item IsNot Nothing Then Return item.Entry
        Return TryCast(lstEntries.SelectedItem, LaunchEntry)
    End Function

    Private Sub OnSelectionChanged(sender As Object, e As EventArgs)
        LoadDetail(SelectedEntry())
    End Sub

    Private Sub LoadDetail(entry As LaunchEntry)
        _loadingDetail = True
        If entry Is Nothing Then
            txtName.Text = "" : txtPath.Text = "" : txtArgs.Text = ""
            txtWorkDir.Text = "" : numDelay.Value = 0 : chkEnabled.Checked = False
        Else
            txtName.Text = entry.Name
            txtPath.Text = entry.ExePath
            txtArgs.Text = entry.Arguments
            txtWorkDir.Text = entry.WorkingDirectory
            numDelay.Value = Math.Max(0, Math.Min(EntryValidator.MaxDelaySeconds, entry.DelaySeconds))
            chkEnabled.Checked = entry.Enabled
        End If
        _loadingDetail = False
    End Sub

    Protected Sub ApplyDetail()
        Dim entry = SelectedEntry()
        If entry Is Nothing Then Return
        entry.Name = txtName.Text.Trim()
        entry.ExePath = LaunchEntry.NormalizePath(txtPath.Text)
        entry.Arguments = txtArgs.Text.Trim()
        entry.WorkingDirectory = txtWorkDir.Text.Trim()
        entry.DelaySeconds = CInt(numDelay.Value)
        entry.Enabled = chkEnabled.Checked
        Dim idx = lstEntries.SelectedIndex
        RefreshEntryList(idx)
    End Sub

    ' ---- 編集操作 ----
    Private Sub OnBrowseExe(sender As Object, e As EventArgs)
        Using dlg As New OpenFileDialog With {
            .Filter = "実行ファイル (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|すべてのファイル (*.*)|*.*",
            .Title = "実行ファイルを選んでください"}
            If dlg.ShowDialog(Me) = DialogResult.OK Then
                txtPath.Text = dlg.FileName
                If txtName.Text.Trim() = "" Then
                    txtName.Text = Path.GetFileNameWithoutExtension(dlg.FileName)
                End If
            End If
        End Using
    End Sub

    Private Sub OnBrowseDir(sender As Object, e As EventArgs)
        Using dlg As New FolderBrowserDialog With {.Description = "作業フォルダを選んでください"}
            If dlg.ShowDialog(Me) = DialogResult.OK Then
                txtWorkDir.Text = dlg.SelectedPath
            End If
        End Using
    End Sub

    Private Sub OnAddFromFile(sender As Object, e As EventArgs)
        Using dlg As New OpenFileDialog With {
            .Filter = "実行ファイル (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|すべてのファイル (*.*)|*.*",
            .Title = "追加するソフトを選んでください", .Multiselect = True}
            If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
            For Each file In dlg.FileNames
                CurrentSet().Entries.Add(New LaunchEntry With {
                    .Name = Path.GetFileNameWithoutExtension(file),
                    .ExePath = file, .Enabled = True})
            Next
            RefreshEntryList(CurrentSet().Entries.Count - 1)
            LogLine($"{dlg.FileNames.Length}件を追加しました。")
        End Using
    End Sub

    Private Sub OnAddBlank(sender As Object, e As EventArgs)
        CurrentSet().Entries.Add(New LaunchEntry With {.Name = "新しいソフト"})
        RefreshEntryList(CurrentSet().Entries.Count - 1)
    End Sub

    Private Sub OnDuplicate(sender As Object, e As EventArgs)
        Dim entry = SelectedEntry()
        If entry Is Nothing Then Return
        Dim copy = entry.Clone()
        copy.Id = Guid.NewGuid().ToString("N")
        copy.Name = entry.Name & " (複製)"
        CurrentSet().Entries.Insert(lstEntries.SelectedIndex + 1, copy)
        RefreshEntryList(lstEntries.SelectedIndex + 1)
    End Sub

    Private Sub OnDelete(sender As Object, e As EventArgs)
        Dim entry = SelectedEntry()
        If entry Is Nothing Then Return
        If MessageBox.Show(Me, $"「{entry.Name}」の登録を削除しますか?",
                           "確認", MessageBoxButtons.YesNo,
                           MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Dim idx = lstEntries.SelectedIndex
        CurrentSet().Entries.Remove(entry)
        RefreshEntryList(idx)
    End Sub

    Private Sub MoveSelected(delta As Integer)
        Dim idx = lstEntries.SelectedIndex
        Dim target = idx + delta
        If idx < 0 OrElse target < 0 OrElse target >= CurrentSet().Entries.Count Then Return
        Dim entry = CurrentSet().Entries(idx)
        CurrentSet().Entries.RemoveAt(idx)
        CurrentSet().Entries.Insert(target, entry)
        RefreshEntryList(target)
    End Sub

    ' ---- 保存 ----
    Protected Sub SaveAll()
        ApplyDetail()
        Dim errors = EntryValidator.ValidateSet(CurrentSet())
        SaveSettingsData()
        If errors.Count > 0 Then
            LogLine("設定を保存しました。ただし次の問題があります:")
            For Each msg In errors
                LogLine("  - " & msg)
            Next
        Else
            LogLine("設定を保存しました。")
        End If
        UpdateStatus()
    End Sub

    ' ---- 起動・終了 ----
    Protected Async Sub OnLaunchAll(sender As Object, e As EventArgs)
        Await LaunchAllAsync()
    End Sub

    Protected Async Function LaunchAllAsync() As Task
        ApplyDetail()
        Dim errors = EntryValidator.ValidateSet(CurrentSet())
        Dim enabledErrors = errors
        If CurrentSet().EnabledEntries().Count = 0 Then
            MessageBox.Show(Me, "有効な登録がありません。ソフトを追加して有効にしてください。",
                            "確認", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If enabledErrors.Count > 0 Then
            Dim msg = "登録内容に問題があります。先に直してください。" & vbLf & vbLf &
                      String.Join(vbLf, enabledErrors)
            MessageBox.Show(Me, msg, "入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        SaveSettingsData()
        btnLaunch.Enabled = False
        _busy = True
        For Each entry In CurrentSet().EnabledEntries()
            _failedIds.Remove(entry.Id)
        Next
        Try
            Dim setSnapshot = CurrentSet().Clone()
            Dim skip = chkSkipRunning.Checked
            Dim result = Await Task.Run(Function() LaunchExecutor.ExecuteLaunch(
                setSnapshot, _runner, _session, skip,
                Sub(seconds) Thread.Sleep(seconds * 1000),
                Sub(message) LogLineThreadSafe(message)))
            For Each failedId In result.FailedIds
                _failedIds.Add(failedId)
            Next
            LogLine($"まとめて起動が終わりました(起動 {result.Started.Count}件 / " &
                    $"スキップ {result.SkippedAlreadyRunning.Count}件 / 失敗 {result.Failed.Count}件)。")
            If result.DoubleLaunchWarnings.Count > 0 Then
                LogLine("二重起動の可能性: " & String.Join("、", result.DoubleLaunchWarnings))
            End If
            If result.Unconfirmed.Count > 0 Then
                LogLine("起動を確認できませんでした: " & String.Join("、", result.Unconfirmed))
            End If
            AfterLaunch(result)
        Finally
            btnLaunch.Enabled = True
            _busy = False
            RefreshStatuses()
            For Each warning In EntryStatusChecker.WarningMessages(_statuses)
                LogLine("状態警告: " & warning)
            Next
        End Try
    End Function

    Protected Sub CloseLaunched(force As Boolean)
        _session.PruneExited(_runner)
        Dim preview = ClosePreviewBuilder.BuildLaunched(
            CurrentSet(), _runner, _session, New CloseOptions())
        If Not preview.HasTargets Then
            LogLine("このアプリが起動したソフトはありません。")
            For Each reason In preview.ExcludedReasons
                LogLine("  対象外: " & reason)
            Next
            RefreshStatuses()
            Return
        End If
        If Not ConfirmClosePreview(preview, force) Then Return
        Dim result = LaunchExecutor.ExecuteClosePreview(
            preview, _runner, _session, force, force,
            New CloseOptions(), Sub(message) LogLine(message))
        LogLine($"終了処理が終わりました(終了 {result.Closed.Count}件 / " &
                $"強制終了 {result.ForceKilled.Count}件 / 失敗 {result.Failed.Count}件)。")
        RefreshStatuses()
    End Sub

    Protected Sub CloseRegistered(force As Boolean)
        Dim preview = ClosePreviewBuilder.BuildRegistered(
            CurrentSet(), _runner, New CloseOptions())
        If Not preview.HasTargets Then
            LogLine("登録パスと一致する起動中プロセスはありません。")
            For Each reason In preview.ExcludedReasons
                LogLine("  対象外: " & reason)
            Next
            RefreshStatuses()
            Return
        End If
        If Not ConfirmClosePreview(preview, force) Then Return
        Dim result = LaunchExecutor.ExecuteClosePreview(
            preview, _runner, _session, force, True,
            New CloseOptions(), Sub(message) LogLine(message))
        Dim action = If(force, "強制終了", "終了")
        LogLine($"{action}処理が終わりました(終了 {result.Closed.Count}件 / " &
                $"強制終了 {result.ForceKilled.Count}件 / 失敗 {result.Failed.Count}件)。")
        RefreshStatuses()
    End Sub

    ''' <summary>終了プレビュー(対象PIDと対象外理由)を出して確認する。</summary>
    Protected Function ConfirmClosePreview(preview As ClosePreview,
                                           force As Boolean) As Boolean
        Dim title = If(force, "強制終了の確認(通常終了を優先)", "まとめて終了の確認")
        If MessageBox.Show(Me, preview.ConfirmationText(force), title,
                           MessageBoxButtons.YesNo,
                           MessageBoxIcon.Warning) <> DialogResult.Yes Then
            LogLine("終了をキャンセルしました。")
            Return False
        End If
        Return True
    End Function

    Private Sub OnForceClose(sender As Object, e As EventArgs)
        _session.PruneExited(_runner)
        If _session.Count > 0 Then
            CloseLaunched(True)
        Else
            CloseRegistered(True)
        End If
    End Sub

    ' ---- ログ ----
    Protected Sub LogLine(message As String)
        txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{vbCrLf}")
    End Sub

    Private Sub LogLineThreadSafe(message As String)
        If InvokeRequired Then
            BeginInvoke(Sub() LogLine(message))
        Else
            LogLine(message)
        End If
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        _statusTimer.Stop()
        Try
            ApplyDetail()
            SaveSettingsData()
        Catch
            ' 終了時の保存失敗で閉じられなくならないようにする
        End Try
        MyBase.OnFormClosing(e)
    End Sub
End Class
