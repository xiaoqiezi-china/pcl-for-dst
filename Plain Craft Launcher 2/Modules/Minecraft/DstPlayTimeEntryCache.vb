''' <summary>
''' 游戏时长统计快照的版本门控。数据变更使版本递增；后台刷新只加载一次，
''' 刷新期间不会启动重复任务，旧版本刷新完成也不会覆盖更新后的脏标记。
''' </summary>
Public Class DstPlayTimeSnapshotGate
    Private ReadOnly GateLock As New Object()
    Private _Version As Long = 0
    Private _SnapshotVersion As Long = -1
    Private _Refreshing As Boolean = False

    Public ReadOnly Property Version As Long
        Get
            SyncLock GateLock
                Return _Version
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property SnapshotVersion As Long
        Get
            SyncLock GateLock
                Return _SnapshotVersion
            End SyncLock
        End Get
    End Property

    Public Function Invalidate() As Long
        SyncLock GateLock
            _Version += 1
            Return _Version
        End SyncLock
    End Function

    ''' <summary>需要刷新且当前没有刷新任务时返回 True，并锁定本次待加载版本。</summary>
    Public Function TryBeginRefresh(ByRef VersionToLoad As Long) As Boolean
        SyncLock GateLock
            If _Refreshing OrElse _SnapshotVersion = _Version Then
                VersionToLoad = _Version
                Return False
            End If
            _Refreshing = True
            VersionToLoad = _Version
            Return True
        End SyncLock
    End Function

    Public Sub EndRefresh(LoadedVersion As Long)
        SyncLock GateLock
            _Refreshing = False
            If LoadedVersion > _SnapshotVersion Then _SnapshotVersion = LoadedVersion
        End SyncLock
    End Sub

    ''' <summary>同步强制刷新成功提交后调用；只允许快照版本前进，不能把新版本倒退成旧版本。</summary>
    Public Sub MarkFresh(LoadedVersion As Long)
        SyncLock GateLock
            If LoadedVersion > _SnapshotVersion Then _SnapshotVersion = LoadedVersion
        End SyncLock
    End Sub

    Public Function IsSnapshotCurrent() As Boolean
        SyncLock GateLock
            Return _SnapshotVersion = _Version
        End SyncLock
    End Function

End Class
