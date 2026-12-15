Imports System.Diagnostics
Imports System.IO

''' <summary>
''' プロセス操作の抽象化。実アプリの起動・終了はRealProcessRunnerだけが行い、
''' selftestではモックに差し替えて検証する。
''' </summary>
Public Interface IProcessRunner
    ''' <summary>起動してPIDを返す。失敗したら-1。</summary>
    Function Start(entry As LaunchEntry) As Integer
    Function IsRunning(pid As Integer) As Boolean
    ''' <summary>ウィンドウを閉じる通常終了を試みる。</summary>
    Function CloseGracefully(pid As Integer) As Boolean
    ''' <summary>強制終了。呼び出し側で確認済みの場合だけ使う。</summary>
    Function ForceKill(pid As Integer) As Boolean
    ''' <summary>登録パスと実行ファイルのフルパスが一致するPIDだけを返す。</summary>
    Function FindByExePath(exePath As String) As List(Of Integer)
End Interface

Public Class RealProcessRunner
    Implements IProcessRunner

    Public Function Start(entry As LaunchEntry) As Integer Implements IProcessRunner.Start
        Dim path = LaunchEntry.NormalizePath(entry.ExePath)
        Dim psi As New ProcessStartInfo With {
            .FileName = path,
            .Arguments = If(entry.Arguments, ""),
            .UseShellExecute = True}
        Dim workDir = If(entry.WorkingDirectory, "").Trim()
        If workDir <> "" AndAlso Directory.Exists(workDir) Then
            psi.WorkingDirectory = workDir
        Else
            Try
                Dim dir = IO.Path.GetDirectoryName(IO.Path.GetFullPath(path))
                If dir <> "" AndAlso Directory.Exists(dir) Then
                    psi.WorkingDirectory = dir
                End If
            Catch
                ' 作業フォルダが決められなくても起動自体は試みる
            End Try
        End If
        Dim proc = Process.Start(psi)
        If proc Is Nothing Then Return -1
        Return proc.Id
    End Function

    Public Function IsRunning(pid As Integer) As Boolean Implements IProcessRunner.IsRunning
        Try
            Dim proc = Process.GetProcessById(pid)
            Return Not proc.HasExited
        Catch
            Return False
        End Try
    End Function

    Public Function CloseGracefully(pid As Integer) As Boolean Implements IProcessRunner.CloseGracefully
        Try
            Dim proc = Process.GetProcessById(pid)
            If proc.HasExited Then Return True
            If proc.MainWindowHandle = IntPtr.Zero Then Return False
            Return proc.CloseMainWindow()
        Catch
            Return False
        End Try
    End Function

    Public Function ForceKill(pid As Integer) As Boolean Implements IProcessRunner.ForceKill
        Try
            Dim proc = Process.GetProcessById(pid)
            If proc.HasExited Then Return True
            proc.Kill()
            Return True
        Catch
            Return False
        End Try
    End Function

    Public Function FindByExePath(exePath As String) As List(Of Integer) Implements IProcessRunner.FindByExePath
        Dim result As New List(Of Integer)()
        Dim target = LaunchEntry.NormalizePath(exePath)
        If target = "" Then Return result
        Dim processName = ""
        Dim targetFull = target
        Try
            processName = IO.Path.GetFileNameWithoutExtension(target)
            targetFull = IO.Path.GetFullPath(target)
        Catch
            Return result
        End Try
        If processName = "" Then Return result
        For Each proc In Process.GetProcessesByName(processName)
            Try
                Dim modulePath = proc.MainModule.FileName
                If String.Equals(IO.Path.GetFullPath(modulePath), targetFull,
                                 StringComparison.OrdinalIgnoreCase) Then
                    result.Add(proc.Id)
                End If
            Catch
                ' 権限等で読めないプロセスは対象にしない(安全側)
            End Try
        Next
        Return result
    End Function
End Class

''' <summary>このアプリが起動したプロセスの記録(エントリID→PID)。</summary>
Public Class LaunchedSession
    Private ReadOnly _map As New Dictionary(Of String, Integer)()

    Public Sub Register(entryId As String, pid As Integer)
        If String.IsNullOrEmpty(entryId) OrElse pid <= 0 Then Return
        _map(entryId) = pid
    End Sub

    Public Function TryGetPid(entryId As String, ByRef pid As Integer) As Boolean
        Return _map.TryGetValue(entryId, pid)
    End Function

    Public Function LaunchedIds() As List(Of String)
        Return _map.Keys.ToList()
    End Function

    Public ReadOnly Property Count As Integer
        Get
            Return _map.Count
        End Get
    End Property

    Public Sub Remove(entryId As String)
        _map.Remove(entryId)
    End Sub

    Public Sub Clear()
        _map.Clear()
    End Sub

    ''' <summary>すでに終了している記録を取り除く。取り除いた件数を返す。</summary>
    Public Function PruneExited(runner As IProcessRunner) As Integer
        Dim removed = 0
        For Each id In _map.Keys.ToList()
            If Not runner.IsRunning(_map(id)) Then
                _map.Remove(id)
                removed += 1
            End If
        Next
        Return removed
    End Function
End Class

Public Class LaunchResult
    Public Property Started As New List(Of String)()
    Public Property SkippedAlreadyRunning As New List(Of String)()
    Public Property Failed As New List(Of String)()
End Class

Public Class CloseResult
    Public Property Closed As New List(Of String)()
    Public Property ForceKilled As New List(Of String)()
    Public Property Failed As New List(Of String)()
    Public Property RefusedNoConfirmation As Boolean = False
End Class

''' <summary>
''' 起動・終了の実行。終了対象は「自分が起動したもの」か
''' 「明示登録したパスと一致するもの」だけに限定する。
''' 強制終了は確認済み(forceConfirmed=True)の場合だけ行う。
''' </summary>
Public Module LaunchExecutor

    Public Function ExecuteLaunch(setData As LaunchSet, runner As IProcessRunner,
                                  session As LaunchedSession,
                                  skipAlreadyRunning As Boolean,
                                  delayAction As Action(Of Integer),
                                  log As Action(Of String)) As LaunchResult
        Dim result As New LaunchResult()
        For Each item In LaunchPlanner.BuildLaunchPlan(setData)
            Dim entry = item.Entry
            If entry.DelaySeconds > 0 AndAlso delayAction IsNot Nothing Then
                log?.Invoke($"{entry.Name}: {entry.DelaySeconds}秒待ってから起動します。")
                delayAction(entry.DelaySeconds)
            End If
            If skipAlreadyRunning Then
                Dim existing = runner.FindByExePath(entry.ExePath)
                If existing.Count > 0 Then
                    ' 自分が起動したものではないので終了対象には入れない
                    result.SkippedAlreadyRunning.Add(entry.Name)
                    log?.Invoke($"{entry.Name}: すでに起動しているためスキップしました(PID {existing(0)})。")
                    Continue For
                End If
            End If
            Try
                Dim pid = runner.Start(entry)
                If pid > 0 Then
                    session.Register(entry.Id, pid)
                    result.Started.Add(entry.Name)
                    log?.Invoke($"{entry.Name}: 起動しました(PID {pid})。")
                Else
                    result.Failed.Add(entry.Name)
                    log?.Invoke($"{entry.Name}: 起動できませんでした。")
                End If
            Catch ex As Exception
                result.Failed.Add(entry.Name)
                log?.Invoke($"{entry.Name}: 起動に失敗しました({ex.Message})。")
            End Try
        Next
        Return result
    End Function

    ''' <summary>自分が起動したものだけを逆順に閉じる。</summary>
    Public Function ExecuteCloseLaunched(setData As LaunchSet, runner As IProcessRunner,
                                         session As LaunchedSession,
                                         force As Boolean, forceConfirmed As Boolean,
                                         log As Action(Of String)) As CloseResult
        Dim result As New CloseResult()
        If force AndAlso Not forceConfirmed Then
            result.RefusedNoConfirmation = True
            log?.Invoke("強制終了は確認が取れていないため実行しませんでした。")
            Return result
        End If
        session.PruneExited(runner)
        For Each entry In LaunchPlanner.BuildClosePlan(setData, session.LaunchedIds())
            Dim pid As Integer
            If Not session.TryGetPid(entry.Id, pid) Then Continue For
            If CloseOne(entry.Name, pid, runner, force, result, log) Then
                session.Remove(entry.Id)
            End If
        Next
        Return result
    End Function

    ''' <summary>
    ''' 明示登録した有効エントリについて、登録パスと一致するプロセスだけを逆順に閉じる。
    ''' 同名でも別パスのプロセスは対象にしない。
    ''' </summary>
    Public Function ExecuteCloseRegistered(setData As LaunchSet, runner As IProcessRunner,
                                           force As Boolean, forceConfirmed As Boolean,
                                           log As Action(Of String)) As CloseResult
        Dim result As New CloseResult()
        If force AndAlso Not forceConfirmed Then
            result.RefusedNoConfirmation = True
            log?.Invoke("強制終了は確認が取れていないため実行しませんでした。")
            Return result
        End If
        For Each entry In LaunchPlanner.BuildRegisteredClosePlan(setData)
            Dim pids = runner.FindByExePath(entry.ExePath)
            If pids.Count = 0 Then
                log?.Invoke($"{entry.Name}: 登録パスと一致する起動中プロセスはありません。")
                Continue For
            End If
            For Each pid In pids
                CloseOne(entry.Name, pid, runner, force, result, log)
            Next
        Next
        Return result
    End Function

    Private Function CloseOne(name As String, pid As Integer, runner As IProcessRunner,
                              force As Boolean, result As CloseResult,
                              log As Action(Of String)) As Boolean
        If Not runner.IsRunning(pid) Then
            result.Closed.Add(name)
            log?.Invoke($"{name}: すでに終了しています(PID {pid})。")
            Return True
        End If
        If runner.CloseGracefully(pid) Then
            result.Closed.Add(name)
            log?.Invoke($"{name}: 終了を依頼しました(PID {pid})。")
            Return True
        End If
        If force Then
            If runner.ForceKill(pid) Then
                result.ForceKilled.Add(name)
                log?.Invoke($"{name}: 強制終了しました(PID {pid})。")
                Return True
            End If
        End If
        result.Failed.Add(name)
        log?.Invoke($"{name}: 終了できませんでした(PID {pid})。手動で閉じてください。")
        Return False
    End Function
End Module
