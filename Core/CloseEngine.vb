Imports System.Diagnostics

''' <summary>一括終了の調整(通常終了の待ち時間など)。</summary>
Public Class CloseOptions
    ''' <summary>通常終了を依頼してから、終了を確認するまで待つ秒数。</summary>
    Public Property GracefulWaitSeconds As Integer = 5
    Public Property PollMilliseconds As Integer = 250
    ''' <summary>待機の実体(ミリ秒)。selftestでは記録だけに差し替える。</summary>
    Public Property WaitAction As Action(Of Integer) =
        Sub(ms) Threading.Thread.Sleep(ms)
    ''' <summary>誤終了防止のため常に対象外にするPID(自アプリ)。-1なら現在のプロセス。</summary>
    Public Property OwnPid As Integer = -1

    Public Function EffectiveOwnPid() As Integer
        If OwnPid > 0 Then Return OwnPid
        Try
            Return Process.GetCurrentProcess().Id
        Catch
            Return -1
        End Try
    End Function
End Class

''' <summary>終了プレビューの1件(確認画面に出したPIDだけを終了する)。</summary>
Public Class CloseTarget
    Public Property Entry As LaunchEntry
    Public Property Pid As Integer
    ''' <summary>「このアプリが起動」または「登録パスと一致」。</summary>
    Public Property Origin As String = ""
End Class

''' <summary>
''' 一括終了のプレビュー。対象と、対象外にした理由を持つ。
''' 確認後にこのプレビューのPIDだけを終了するので、確認後に増えた
''' プロセスや同名別パスのプロセスを誤って閉じることがない。
''' </summary>
Public Class ClosePreview
    Public Property Targets As New List(Of CloseTarget)()
    Public Property ExcludedReasons As New List(Of String)()

    Public ReadOnly Property HasTargets As Boolean
        Get
            Return Targets.Count > 0
        End Get
    End Property

    Public Function ConfirmationText(force As Boolean) As String
        Dim lines As New List(Of String)()
        If force Then
            lines.Add("まず通常終了を試し、待っても閉じないものだけ強制終了します。")
            lines.Add("強制終了では未保存データが失われる場合があります。")
        Else
            lines.Add("次のソフトに通常終了(ウィンドウを閉じる)を依頼します。")
            lines.Add("強制終了はしません。未保存の確認が出たソフトはそのまま残ります。")
        End If
        lines.Add("")
        For Each t In Targets
            lines.Add($"・{t.Entry.Name} (PID {t.Pid} / {t.Origin})")
        Next
        If ExcludedReasons.Count > 0 Then
            lines.Add("")
            lines.Add("対象外:")
            For Each reason In ExcludedReasons
                lines.Add("・" & reason)
            Next
        End If
        lines.Add("")
        lines.Add("この一覧のプロセスだけが対象です。よろしいですか?")
        Return String.Join(vbLf, lines)
    End Function
End Class

''' <summary>一括終了プレビューの組み立て(副作用なし)。</summary>
Public Module ClosePreviewBuilder

    Public Function BuildLaunched(setData As LaunchSet, runner As IProcessRunner,
                                  session As LaunchedSession,
                                  options As CloseOptions) As ClosePreview
        Dim preview As New ClosePreview()
        If setData Is Nothing OrElse session Is Nothing Then Return preview
        Dim opts = If(options, New CloseOptions())
        Dim seenPids As New HashSet(Of Integer)()
        For Each entry In LaunchPlanner.BuildClosePlan(setData, session.LaunchedIds())
            Dim pid As Integer
            If Not session.TryGetPid(entry.Id, pid) Then Continue For
            AddTarget(preview, entry, pid, "このアプリが起動", runner, opts, seenPids)
        Next
        Return preview
    End Function

    Public Function BuildRegistered(setData As LaunchSet, runner As IProcessRunner,
                                    options As CloseOptions) As ClosePreview
        Dim preview As New ClosePreview()
        If setData Is Nothing Then Return preview
        Dim opts = If(options, New CloseOptions())
        Dim seenPids As New HashSet(Of Integer)()
        For Each entry In setData.Entries
            If Not entry.Enabled Then
                preview.ExcludedReasons.Add($"{entry.Name}: 無効のため対象外")
            End If
        Next
        For Each entry In LaunchPlanner.BuildRegisteredClosePlan(setData)
            Dim pids = runner.FindByExePath(entry.ExePath)
            If pids.Count = 0 Then
                preview.ExcludedReasons.Add($"{entry.Name}: 登録パスと一致する起動中プロセスなし")
                Continue For
            End If
            For Each pid In pids
                AddTarget(preview, entry, pid, "登録パスと一致", runner, opts, seenPids)
            Next
        Next
        Return preview
    End Function

    Private Sub AddTarget(preview As ClosePreview, entry As LaunchEntry, pid As Integer,
                          origin As String, runner As IProcessRunner,
                          opts As CloseOptions, seenPids As HashSet(Of Integer))
        If pid <= 4 Then
            preview.ExcludedReasons.Add($"{entry.Name}: PID {pid} はシステム側のため対象外")
            Return
        End If
        If pid = opts.EffectiveOwnPid() Then
            preview.ExcludedReasons.Add($"{entry.Name}: 自アプリ自身のため対象外")
            Return
        End If
        If Not seenPids.Add(pid) Then
            preview.ExcludedReasons.Add($"{entry.Name}: PID {pid} はすでに一覧にあるため重複除外")
            Return
        End If
        If Not runner.IsRunning(pid) Then
            preview.ExcludedReasons.Add($"{entry.Name}: PID {pid} はすでに終了")
            Return
        End If
        preview.Targets.Add(New CloseTarget With {
            .Entry = entry, .Pid = pid, .Origin = origin})
    End Sub
End Module
