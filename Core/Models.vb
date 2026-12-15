Imports System.IO

''' <summary>起動セットに登録する1つのソフト。</summary>
Public Class LaunchEntry
    Public Property Id As String = Guid.NewGuid().ToString("N")
    Public Property Name As String = ""
    Public Property ExePath As String = ""
    Public Property Arguments As String = ""
    Public Property WorkingDirectory As String = ""
    ''' <summary>このソフトを起動する前に待つ秒数(0から600)。</summary>
    Public Property DelaySeconds As Integer = 0
    Public Property Enabled As Boolean = True
    Public Property Note As String = ""

    Public Function Clone() As LaunchEntry
        Return New LaunchEntry With {
            .Id = Id, .Name = Name, .ExePath = ExePath,
            .Arguments = Arguments, .WorkingDirectory = WorkingDirectory,
            .DelaySeconds = DelaySeconds, .Enabled = Enabled, .Note = Note}
    End Function

    Public Function ProcessName() As String
        Try
            Return Path.GetFileNameWithoutExtension(NormalizePath(ExePath))
        Catch
            Return ""
        End Try
    End Function

    Public Overrides Function ToString() As String
        Dim mark = If(Enabled, "[有効]", "[無効]")
        Dim delay = If(DelaySeconds > 0, $" (待機{DelaySeconds}秒)", "")
        Return $"{mark} {Name}{delay} - {ExePath}"
    End Function

    Public Shared Function NormalizePath(path As String) As String
        If path Is Nothing Then Return ""
        Dim p = path.Trim()
        If p.Length >= 2 AndAlso p.StartsWith("""") AndAlso p.EndsWith("""") Then
            p = p.Substring(1, p.Length - 2).Trim()
        End If
        Return p
    End Function
End Class

''' <summary>まとめて起動・終了するソフトの集まり(1セット)。</summary>
Public Class LaunchSet
    Public Property Name As String = "既定"
    Public Property Entries As New List(Of LaunchEntry)()

    Public Function Clone() As LaunchSet
        Dim copy As New LaunchSet With {.Name = Name}
        For Each e In Entries
            copy.Entries.Add(e.Clone())
        Next
        Return copy
    End Function

    Public Function EnabledEntries() As List(Of LaunchEntry)
        Return Entries.Where(Function(e) e.Enabled).ToList()
    End Function
End Class

Public Class LaunchPlanItem
    Public Property Entry As LaunchEntry
    Public Property Order As Integer
    ''' <summary>開始からこのソフトの起動までの累計待機秒数。</summary>
    Public Property CumulativeDelaySeconds As Integer
End Class

''' <summary>起動・終了の順序計画(副作用なし)。</summary>
Public Module LaunchPlanner

    Public Function BuildLaunchPlan(setData As LaunchSet) As List(Of LaunchPlanItem)
        Dim plan As New List(Of LaunchPlanItem)()
        If setData Is Nothing Then Return plan
        Dim cumulative = 0
        Dim order = 0
        For Each e In setData.EnabledEntries()
            cumulative += Math.Max(0, e.DelaySeconds)
            order += 1
            plan.Add(New LaunchPlanItem With {
                .Entry = e, .Order = order,
                .CumulativeDelaySeconds = cumulative})
        Next
        Return plan
    End Function

    ''' <summary>
    ''' 終了計画。起動時と逆順にし、自分が起動したもの(launchedIds)だけを対象にする。
    ''' </summary>
    Public Function BuildClosePlan(setData As LaunchSet,
                                   launchedIds As IEnumerable(Of String)) As List(Of LaunchEntry)
        Dim result As New List(Of LaunchEntry)()
        If setData Is Nothing OrElse launchedIds Is Nothing Then Return result
        Dim ids As New HashSet(Of String)(launchedIds)
        For i = setData.Entries.Count - 1 To 0 Step -1
            Dim e = setData.Entries(i)
            If ids.Contains(e.Id) Then result.Add(e)
        Next
        Return result
    End Function

    ''' <summary>明示登録した有効エントリの終了計画(逆順)。</summary>
    Public Function BuildRegisteredClosePlan(setData As LaunchSet) As List(Of LaunchEntry)
        Dim result As New List(Of LaunchEntry)()
        If setData Is Nothing Then Return result
        Dim enabled = setData.EnabledEntries()
        For i = enabled.Count - 1 To 0 Step -1
            result.Add(enabled(i))
        Next
        Return result
    End Function

    Public Function EstimateTotalDelaySeconds(setData As LaunchSet) As Integer
        Dim plan = BuildLaunchPlan(setData)
        If plan.Count = 0 Then Return 0
        Return plan(plan.Count - 1).CumulativeDelaySeconds
    End Function
End Module

''' <summary>登録内容の検証。問題は日本語メッセージの一覧で返す。</summary>
Public Module EntryValidator
    Public Const MaxDelaySeconds As Integer = 600
    Private ReadOnly AllowedExtensions As String() = {".exe", ".bat", ".cmd", ".lnk"}

    Public Function ValidateEntry(entry As LaunchEntry) As List(Of String)
        Dim errors As New List(Of String)()
        If entry Is Nothing Then
            errors.Add("エントリがありません。")
            Return errors
        End If
        Dim label = If(String.IsNullOrWhiteSpace(entry.Name), "(名前なし)", entry.Name.Trim())
        If String.IsNullOrWhiteSpace(entry.Name) Then
            errors.Add($"{label}: 名前を入力してください。")
        End If
        Dim path = LaunchEntry.NormalizePath(entry.ExePath)
        If String.IsNullOrWhiteSpace(path) Then
            errors.Add($"{label}: 実行ファイルのパスを入力してください。")
        Else
            Dim ext = ""
            Try
                ext = IO.Path.GetExtension(path).ToLowerInvariant()
            Catch
                ext = ""
            End Try
            If Not AllowedExtensions.Contains(ext) Then
                errors.Add($"{label}: 実行ファイルは .exe / .bat / .cmd / .lnk のいずれかにしてください。")
            End If
        End If
        If entry.DelaySeconds < 0 OrElse entry.DelaySeconds > MaxDelaySeconds Then
            errors.Add($"{label}: 待機秒数は0から{MaxDelaySeconds}の範囲にしてください。")
        End If
        Return errors
    End Function

    Public Function ValidateSet(setData As LaunchSet) As List(Of String)
        Dim errors As New List(Of String)()
        If setData Is Nothing Then
            errors.Add("起動セットがありません。")
            Return errors
        End If
        If String.IsNullOrWhiteSpace(setData.Name) Then
            errors.Add("セット名を入力してください。")
        End If
        For Each e In setData.Entries
            errors.AddRange(ValidateEntry(e))
        Next
        ' 重複チェック(名前 / パス+引数)
        Dim names As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Dim paths As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        For Each e In setData.Entries
            Dim n = If(e.Name, "").Trim()
            If n <> "" Then
                If names.ContainsKey(n) Then
                    errors.Add($"名前「{n}」が重複しています。")
                Else
                    names(n) = 1
                End If
            End If
            Dim key = LaunchEntry.NormalizePath(e.ExePath) & "|" & If(e.Arguments, "").Trim()
            If LaunchEntry.NormalizePath(e.ExePath) <> "" Then
                If paths.ContainsKey(key) Then
                    errors.Add($"「{n}」と同じパス・引数の登録が重複しています。")
                Else
                    paths(key) = 1
                End If
            End If
        Next
        Return errors
    End Function
End Module
