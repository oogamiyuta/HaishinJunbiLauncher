Imports System.IO
Imports System.Text
Imports System.Text.Json

''' <summary>無料版の設定(1セット)。有料版はプロファイル側で管理する。</summary>
Public Class AppSettings
    Public Property CurrentSet As New LaunchSet()
    Public Property SkipAlreadyRunning As Boolean = True
End Class

''' <summary>設定の読み書き(%AppData%\HaishinJunbiLauncher)。無料版/有料版で共通の場所。</summary>
Public Module SettingsStore

    Public ReadOnly JsonOptions As New JsonSerializerOptions With {
        .WriteIndented = True,
        .Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}

    Public Function SettingsDirectory() As String
        Return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HaishinJunbiLauncher")
    End Function

    Public Function DefaultSettingsPath() As String
        Return Path.Combine(SettingsDirectory(), "settings.json")
    End Function

    Public Function LoadSettings(path As String) As AppSettings
        Try
            If File.Exists(path) Then
                Dim loaded = JsonSerializer.Deserialize(Of AppSettings)(
                    File.ReadAllText(path, Encoding.UTF8), JsonOptions)
                If loaded IsNot Nothing Then
                    If loaded.CurrentSet Is Nothing Then loaded.CurrentSet = New LaunchSet()
                    If loaded.CurrentSet.Entries Is Nothing Then
                        loaded.CurrentSet.Entries = New List(Of LaunchEntry)()
                    End If
                    Return loaded
                End If
            End If
        Catch
            ' 壊れた設定は既定に戻す
        End Try
        Return New AppSettings()
    End Function

    Public Sub SaveSettings(path As String, settings As AppSettings)
        SaveJson(path, settings)
    End Sub

    Public Sub SaveJson(Of T)(path As String, value As T)
        Directory.CreateDirectory(IO.Path.GetDirectoryName(IO.Path.GetFullPath(path)))
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions),
                          New UTF8Encoding(False))
    End Sub

    Public Function LoadJson(Of T)(path As String) As T
        If Not File.Exists(path) Then Return Nothing
        Return JsonSerializer.Deserialize(Of T)(
            File.ReadAllText(path, Encoding.UTF8), JsonOptions)
    End Function
End Module
