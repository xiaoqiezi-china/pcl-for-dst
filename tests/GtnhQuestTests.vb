Imports System.Linq

Module GtnhQuestTests
    Private Sub Check(Condition As Boolean, Message As String)
        If Not Condition Then Throw New Exception("GTNH 任务书：" & Message)
    End Sub

    Private Function ReadPlayer(Root As String) As GtnhQuestPlayerProgress
        Dim Save = GtnhProgressReadSave(Root)
        Check(Save.Readable AndAlso Save.Players.Count = 1, "读取玩家 " & Save.ErrorText)
        Return Save.Players.Single()
    End Function

    Sub Main()
        Dim Root = Path.Combine(Path.GetTempPath(), "dpcl-quest-" & Guid.NewGuid().ToString("N"))
        Dim Base = Path.Combine(Root, "betterquesting")
        Dim Db = Path.Combine(Base, "QuestDatabase.json")
        Dim Progress = Path.Combine(Base, "QuestProgress", "test.json")
        Dim Names = Path.Combine(Base, "NameCache.json")
        Directory.CreateDirectory(Path.GetDirectoryName(Progress))
        Try
            '章节先出现；故意混入重复 ID、失效引用和深层同名字段。
            Dim Database = "{
              'questLines:9':{'a':{'quests:9':{'a':{'questIDLow:4':99},'b':{'questIDLow:4':42,'questIDHigh:4':-4}},
                'properties:10':{'betterquesting:10':{'name:8':'Endgame Goals'}}}},
              'questDatabase:9':{
                'a':{'preRequisites:9':{'a':{'questIDLow:4':1}},'questIDHigh:4':-4,'questIDLow:4':'42',
                  'properties:10':{'betterquesting:10':{'name:8':'§6Tier 13 (UXV)'}}},
                'b':{'questIDLow:4':2598,'properties:10':{'betterquesting:10':{'icon:10':{'id:8':'SGCraft:sgIrisUpgrade'}}}},
                'c':{'questIDLow:4':66,'properties:10':{'betterquesting:10':{'icon:10':{'id:8':'gregtech:gt.metaitem.01','Damage:2':32700}}}},
                'd':{'questIDLow:4':68,'properties:10':{'betterquesting:10':{'icon:10':{'id:8':'IC2:itemPartCircuit'}}}},
                'e':{'questIDLow:4':68}
              }
            }".Replace("'"c, """"c)
            Dim Done = "{'questProgress:9':{
              'a':{'completed:9':{'a':{}},'questIDLow:4':66},
              'b':{'questIDLow:4':2598,'completed:9':{},'other':{'completed:9':{'a':1}}},
              'c':{'questIDLow:4':99,'completed:9':{'a':{}}}
            }}".Replace("'"c, """"c)
            File.WriteAllText(Db, Database)
            File.WriteAllText(Names, "{""nameCache:9"":{""a"":{""uuid:8"":""TEST"",""name:8"":""Player""}}}")
            File.WriteAllText(Progress, Done)
            Dim Player = ReadPlayer(Root)
            Check(Player.Total = 4 AndAlso Player.Completed = 1 AndAlso Player.HighestVoltage = "ULV" AndAlso Not Player.StargateCompleted, "去重及 ULV")
            '锁住数据库：只要摘要仍有效，就不应再次打开数据库文件。
            Using Locked = File.Open(Db, FileMode.Open, FileAccess.Read, FileShare.None)
                Dim Stamp = File.GetLastWriteTimeUtc(Progress)
                File.WriteAllText(Progress, Done.Replace("66", "68"))
                File.SetLastWriteTimeUtc(Progress, Stamp.AddMinutes(-1))
                Check(ReadPlayer(Root).HighestVoltage = "LV", "同长度但时间回退时更新玩家进度")
                File.WriteAllText(Progress, "{""questProgress:9"":{""a"":{""completed:9"":{""a"":1},""questIDLow:4"":2598},
                    ""b"":{""questIDHigh:4"":-4,""questIDLow:4"":42,""completed:9"":{""a"":1}}}}")
                File.SetLastWriteTimeUtc(Progress, Stamp.AddMinutes(-1))
                Player = ReadPlayer(Root)
                Check(Player.StargateCompleted AndAlso Player.Completed = 2 AndAlso Player.HighestVoltage = "UXV", "时间相同但长度改变时重读")
                Check(Player.CurrentChapter = "Endgame Goals" AndAlso Player.CurrentChapterTotal = 1 AndAlso Player.CurrentChapterCompleted = 1, "章节关联")
            End Using
            File.WriteAllText(Db, Database.Substring(0, Database.Length - 1))
            Check(Not GtnhProgressReadSave(Root).Readable, "截断数据库不能回退到旧进度")
            File.WriteAllText(Db, Database.Replace("sgIrisUpgrade", "other"))
            Check(Not ReadPlayer(Root).StargateCompleted, "修复数据库后重读，不能仅凭 ID 判定星门")
            Console.WriteLine("GTNH 任务书测试通过")
        Finally
            Directory.Delete(Root, True)
        End Try
    End Sub
End Module

'仅使用临时存档，不连接启动器配置、成就通知或真实游戏目录。
Module QuestTestHost
    Public McFolderSelected As String
    Public FrmMy As Object
    Public Function IsGtnhRuntimeAtPath(Folder As String) As Boolean
        Return False
    End Function
    Public Sub RunInNewThread(Work As Action, Name As String, Priority As ThreadPriority)
        Throw New NotSupportedException()
    End Sub
    Public Sub RunInUi(Work As Action)
        Throw New NotSupportedException()
    End Sub
End Module

Class McInstance
    Public PathIndie, Name As String
    Public Sub New(Folder As String)
        Throw New NotSupportedException()
    End Sub
End Class

Module Settings
    Public Function [Get](Of T)(Key As String) As T
        Throw New NotSupportedException()
    End Function
End Module

Module DstAchievements
    Public Function RecordGtnhQuests(Names As IEnumerable(Of String), Stargate As Boolean) As Boolean
        Throw New NotSupportedException()
    End Function
End Module

Module Logger
    Public Sub Warn(Ex As Exception, Message As String)
    End Sub
    Public Sub Info(Message As String)
    End Sub
End Module

Module PathUtils
    Public Function AddSlashSuffix(Folder As String) As String
        Return Folder.TrimEnd("\"c) & "\"
    End Function
    Public Function ForApi(Folder As String) As String
        Return Folder
    End Function
    Public Function RemoveExtendedPrefix(Folder As String) As String
        Return Folder
    End Function
End Module

Module FileUtils
    Public Function Exists(FilePath As String) As Boolean
        Return File.Exists(FilePath)
    End Function
End Module

Module DirectoryUtils
    Public Function Exists(Folder As String) As Boolean
        Return Directory.Exists(Folder)
    End Function
    Public Function EnumerateDirectories(Folder As String, Recursive As Boolean) As IEnumerable(Of String)
        Return Directory.EnumerateDirectories(Folder)
    End Function
    Public Function EnumerateFiles(Folder As String, Recursive As Boolean, Pattern As String) As IEnumerable(Of String)
        Return Directory.EnumerateFiles(Folder, Pattern)
    End Function
End Module
