' 無料版/有料版の出し分け(無料版ビルド)。
' 無料版: 起動・終了セットの登録とワンクリック実行(1セット)。
' 有料版(BOOTHで販売予定): 複数プロファイル切替、配信開始時の自動告知文生成
' (Discord/X投稿文の生成とコピー。実送信はしない)、タイマー起動。
' 有料版の実装はこのリポジトリには含まれず、無料版では案内表示のみ行う。

Public Enum Edition
    Free = 0
    Pro = 1
End Enum

Public Module EditionGate
    Public ReadOnly Property Current As Edition
        Get
            Return Edition.Free
        End Get
    End Property
    Public ReadOnly Property IsPro As Boolean
        Get
            Return False
        End Get
    End Property
    Public ReadOnly Property DisplayName As String
        Get
            Return "無料版"
        End Get
    End Property
    Public ReadOnly Property CanLaunchSet As Boolean
        Get
            Return True
        End Get
    End Property
    Public ReadOnly Property CanCloseSet As Boolean
        Get
            Return True
        End Get
    End Property
    Public ReadOnly Property CanUseProfiles As Boolean
        Get
            Return False
        End Get
    End Property
    Public ReadOnly Property CanGenerateAnnouncement As Boolean
        Get
            Return False
        End Get
    End Property
    Public ReadOnly Property CanUseTimerLaunch As Boolean
        Get
            Return False
        End Get
    End Property
End Module
