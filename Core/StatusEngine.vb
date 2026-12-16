''' <summary>アプリごとの起動状態。</summary>
Public Enum EntryRunState
    Disabled = 0
    NotRunning = 1
    RunningByApp = 2
    RunningExisting = 3
    DuplicateRunning = 4
    LaunchFailed = 5
End Enum

''' <summary>1つの登録ソフトの起動状態(表示用)。</summary>
Public Class EntryStatus
    Public Property Entry As LaunchEntry
    Public Property State As EntryRunState
    Public Property Pids As New List(Of Integer)()
    Public Property Message As String = ""

    ''' <summary>一覧の先頭に出すランプ表示。</summary>
    Public ReadOnly Property LampText As String
        Get
            Select Case State
                Case EntryRunState.RunningByApp
                    Return "[●起動中]"
                Case EntryRunState.RunningExisting
                    Return "[●起動中(既存)]"
                Case EntryRunState.DuplicateRunning
                    Return "[⚠二重起動]"
                Case EntryRunState.LaunchFailed
                    Return "[×起動失敗]"
                Case EntryRunState.Disabled
                    Return "[－無効]"
                Case Else
                    Return "[○未起動]"
            End Select
        End Get
    End Property

    Public ReadOnly Property DisplayText As String
        Get
            Dim pidText = If(Pids.Count > 0,
                             " PID " & String.Join(",", Pids), "")
            Dim delay = If(Entry IsNot Nothing AndAlso Entry.DelaySeconds > 0,
                           $" (待機{Entry.DelaySeconds}秒)", "")
            Return $"{LampText} {Entry.Name}{delay}{pidText} - {Entry.ExePath}"
        End Get
    End Property
End Class

''' <summary>
''' アプリごとの起動状態表示と二重起動・起動失敗の検知。
''' 判定は「登録パスと一致するプロセス」と「このアプリが起動した記録」だけを使う。
''' 同名でも別パスのプロセスは起動中として数えない。
''' </summary>
Public Module EntryStatusChecker

    Public Function CheckAll(setData As LaunchSet, runner As IProcessRunner,
                             session As LaunchedSession,
                             failedIds As IEnumerable(Of String)) As List(Of EntryStatus)
        Dim result As New List(Of EntryStatus)()
        If setData Is Nothing Then Return result
        Dim failed As New HashSet(Of String)(If(failedIds, Enumerable.Empty(Of String)()))
        For Each entry In setData.Entries
            result.Add(CheckOne(entry, runner, session, failed))
        Next
        Return result
    End Function

    Public Function CheckOne(entry As LaunchEntry, runner As IProcessRunner,
                             session As LaunchedSession,
                             failedIds As IEnumerable(Of String)) As EntryStatus
        Dim status As New EntryStatus With {.Entry = entry}
        If entry Is Nothing Then
            status.State = EntryRunState.NotRunning
            status.Message = "登録がありません。"
            Return status
        End If
        Dim pids As New List(Of Integer)()
        Try
            If runner IsNot Nothing Then pids = runner.FindByExePath(entry.ExePath)
        Catch
            pids = New List(Of Integer)()
        End Try
        status.Pids = pids.Distinct().OrderBy(Function(p) p).ToList()

        Dim sessionPid As Integer = -1
        Dim hasSession = session IsNot Nothing AndAlso
                         session.TryGetPid(entry.Id, sessionPid) AndAlso
                         runner IsNot Nothing AndAlso runner.IsRunning(sessionPid)
        If hasSession AndAlso Not status.Pids.Contains(sessionPid) Then
            ' 起動直後などでパス照合にまだ出ない場合も、自アプリ起動分は起動中とみなす
            status.Pids.Add(sessionPid)
            status.Pids.Sort()
        End If

        If Not entry.Enabled Then
            status.State = EntryRunState.Disabled
            status.Message = If(status.Pids.Count > 0,
                                "無効ですが起動中のプロセスがあります。",
                                "無効のため起動・終了の対象外です。")
        ElseIf status.Pids.Count >= 2 Then
            status.State = EntryRunState.DuplicateRunning
            status.Message = $"同じ登録パスで{status.Pids.Count}件起動しています。二重起動の可能性があります。"
        ElseIf status.Pids.Count = 1 AndAlso hasSession Then
            status.State = EntryRunState.RunningByApp
            status.Message = "このアプリが起動しました。"
        ElseIf status.Pids.Count = 1 Then
            status.State = EntryRunState.RunningExisting
            status.Message = "すでに起動しています(このアプリが起動したものではありません)。"
        ElseIf failedIds IsNot Nothing AndAlso failedIds.Contains(entry.Id) Then
            status.State = EntryRunState.LaunchFailed
            status.Message = "前回のまとめて起動で起動できませんでした。パスや権限を確認してください。"
        Else
            status.State = EntryRunState.NotRunning
            status.Message = "起動していません。"
        End If
        Return status
    End Function

    ''' <summary>二重起動・起動失敗だけを警告文の一覧で返す。</summary>
    Public Function WarningMessages(statuses As IEnumerable(Of EntryStatus)) As List(Of String)
        Dim result As New List(Of String)()
        If statuses Is Nothing Then Return result
        For Each s In statuses
            If s.State = EntryRunState.DuplicateRunning OrElse
               s.State = EntryRunState.LaunchFailed Then
                result.Add($"{s.Entry.Name}: {s.Message}")
            End If
        Next
        Return result
    End Function

    Public Function SummaryText(statuses As IEnumerable(Of EntryStatus)) As String
        Dim list = If(statuses, Enumerable.Empty(Of EntryStatus)()).ToList()
        Dim running = list.Where(Function(s) s.State = EntryRunState.RunningByApp OrElse
                                             s.State = EntryRunState.RunningExisting).Count()
        Dim duplicate = list.Where(Function(s) s.State = EntryRunState.DuplicateRunning).Count()
        Dim failed = list.Where(Function(s) s.State = EntryRunState.LaunchFailed).Count()
        Dim notRunning = list.Where(Function(s) s.State = EntryRunState.NotRunning).Count()
        Return $"起動中 {running}件 / 未起動 {notRunning}件 / 二重起動 {duplicate}件 / 起動失敗 {failed}件"
    End Function
End Module
