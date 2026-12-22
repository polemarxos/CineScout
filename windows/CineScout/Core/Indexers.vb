Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text.Encodings.Web
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks
Imports Microsoft.Data.Sqlite

''' <summary>Only the indexers of the portable Prowlarr: into a small file, and back.</summary>
Partial Public Class PortableServer
    Private Const Mark As String = "cinescout-indexers"
    Private Shared ReadOnly Tables As String() = {"Indexers", "IndexerProxies", "Tags", "AppSyncProfiles"}

    ''' <summary>Works while the server runs. Returns how many indexers were saved; without any, no file is written.</summary>
    Public Function SaveIndexers(target As String) As Integer
        Dim all = ReadTables(DbPath), n = all("Indexers").Count
        If n = 0 Then Return 0
        Dim o As New JsonObject From {{"file", Mark}, {"version", 1}}
        For Each t In Tables
            o(t) = New JsonArray(all(t).Select(Function(r) CType(New JsonObject(r.Select(Function(kv) KeyValuePair.Create(kv.Key, CType(If(kv.Value Is Nothing, Nothing, If(TypeOf kv.Value Is Long, JsonValue.Create(CLng(kv.Value)), If(TypeOf kv.Value Is Double, JsonValue.Create(CDbl(kv.Value)), JsonValue.Create(kv.Value.ToString())))), JsonNode)))), JsonNode)).ToArray())
        Next
        Dim half = target & ".part"
        Try
            File.WriteAllText(half, o.ToJsonString(New JsonSerializerOptions With {.WriteIndented = True, .Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping}))
            File.Move(half, target, True)
        Finally
            If File.Exists(half) Then File.Delete(half)
        End Try
        Return n
    End Function

    ''' <summary>
    ''' From a file of SaveIndexers, or only the indexers out of a whole backup of any Prowlarr. An indexer with the same name is replaced,
    ''' the others that are already there stay. Sign-in, API key, download clients and all other settings are not touched.
    ''' </summary>
    Public Async Function ImportIndexersAsync(name As String, ct As CancellationToken) As Task(Of (Added As Integer, Replaced As Integer))
        Directory.CreateDirectory(DataDir)
        Dim fresh = Path.Combine(DataDir, "import.db"), kept = Path.Combine(DataDir, "before-import.db")
        Dim all = Await Task.Run(Function() ReadIndexerFile(name, fresh), ct).ConfigureAwait(False)
        If all("Indexers").Count = 0 Then Throw New ImportException("noindexers")
        ' Never started yet: Prowlarr makes its database first.
        If Not File.Exists(DbPath) Then Await StartAsync(ct).ConfigureAwait(False)
        Await StopAsync().ConfigureAwait(False)
        Dim count As (Added As Integer, Replaced As Integer), problem As Exception = Nothing
        Try
            count = Await Task.Run(Function()
                                       DropDb(fresh)
                                       Using a As New SqliteConnection(Source(DbPath)), b As New SqliteConnection(Source(fresh))
                                           a.Open() : b.Open()
                                           a.BackupDatabase(b)
                                           Run(b, "PRAGMA journal_mode = DELETE")
                                           Return Merge(b, all)
                                       End Using
                                   End Function).ConfigureAwait(False)
        Catch ex As Exception When TypeOf ex Is SqliteException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            problem = ex
        End Try
        If problem IsNot Nothing Then
            DropDb(fresh)
            Await StartAsync(ct).ConfigureAwait(False)
            Throw New ImportException("notindexers", problem.Message)
        End If
        Await SwapAsync(fresh, kept, "", "", ct).ConfigureAwait(False)
        Return count
    End Function

    Private Shared Sub DropDb(db As String)
        For Each x In {"", "-wal", "-shm"}
            File.Delete(db & x)
        Next
    End Sub

    Private Shared Function ReadIndexerFile(name As String, temp As String) As Dictionary(Of String, List(Of Dictionary(Of String, Object)))
        Dim zipped As Boolean
        Using f = File.OpenRead(name)
            zipped = f.ReadByte() = AscW("P"c) AndAlso f.ReadByte() = AscW("K"c)
            If Not zipped AndAlso f.Length > 100_000_000 Then Throw New ImportException("notindexers")
        End Using
        Try
            If zipped Then
                DropDb(temp)
                Try
                    Extract(name, temp)
                    Return ReadTables(temp)
                Finally
                    DropDb(temp)
                End Try
            End If
            Dim o = TryCast(JsonNode.Parse(File.ReadAllText(name)), JsonObject)
            If o Is Nothing OrElse If(o("file")?.ToString(), "") <> Mark Then Throw New ImportException("notindexers")
            Return Tables.ToDictionary(Function(t) t, Function(t) If(TryCast(o(t), JsonArray), New JsonArray()).OfType(Of JsonObject)().Select(
                Function(r) r.ToDictionary(Function(kv) kv.Key, Function(kv) Plain(kv.Value), StringComparer.OrdinalIgnoreCase)).ToList())
        Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is SqliteException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is InvalidOperationException
            Throw New ImportException("notindexers", ex.Message)
        Catch ex As ImportException When ex.Code = "notbackup"
            Throw New ImportException("notindexers", ex.Message)
        End Try
    End Function

    Private Shared Function Plain(n As JsonNode) As Object
        If n Is Nothing Then Return Nothing
        If n.GetValueKind() = JsonValueKind.Number Then
            Dim whole As Long
            If n.AsValue().TryGetValue(whole) Then Return whole
            Return n.GetValue(Of Double)()
        End If
        Return n.ToString()
    End Function

    Private Shared Function Columns(c As SqliteConnection, table As String) As List(Of (Name As String, Type As String, Must As Boolean))
        Dim r As New List(Of (Name As String, Type As String, Must As Boolean))
        Using q = c.CreateCommand()
            q.CommandText = "SELECT name, type, ""notnull"" = 1 AND dflt_value IS NULL AND pk = 0 FROM pragma_table_info('" & table & "')"
            Using d = q.ExecuteReader()
                While d.Read()
                    r.Add((d.GetString(0), d.GetString(1), d.GetInt64(2) = 1))
                End While
            End Using
        End Using
        Return r
    End Function

    Private Shared Function ReadTables(db As String) As Dictionary(Of String, List(Of Dictionary(Of String, Object)))
        Dim all As New Dictionary(Of String, List(Of Dictionary(Of String, Object)))
        Using c As New SqliteConnection(Source(db))
            c.Open()
            For Each t In Tables
                Dim rows As New List(Of Dictionary(Of String, Object))
                all(t) = rows
                If Columns(c, t).Count = 0 Then Continue For
                Using q = c.CreateCommand()
                    q.CommandText = "SELECT * FROM """ & t & """ ORDER BY ""Id"""
                    Using d = q.ExecuteReader()
                        While d.Read()
                            Dim i = d
                            rows.Add(Enumerable.Range(0, d.FieldCount).ToDictionary(Function(k) i.GetName(k), Function(k) If(i.IsDBNull(k), Nothing, i.GetValue(k)), StringComparer.OrdinalIgnoreCase))
                        End While
                    End Using
                End Using
            Next
        End Using
        Return all
    End Function

    ' Numbers of tags, profiles and indexers mean something else in every Prowlarr, so all of them are found again by name.
    Private Shared Function Merge(c As SqliteConnection, all As Dictionary(Of String, List(Of Dictionary(Of String, Object)))) As (Integer, Integer)
        Dim text = Function(r As Dictionary(Of String, Object), k As String) If(r.GetValueOrDefault(k)?.ToString(), "")
        Dim added = 0, replaced = 0
        Using tx = c.BeginTransaction()
            Dim tagIds As New Dictionary(Of String, Long)
            Dim tags = Function(r As Dictionary(Of String, Object)) As String
                           Dim ids As New List(Of Long)
                           For Each old In If(TryCast(JsonNode.Parse(If(text(r, "Tags") = "", "[]", text(r, "Tags"))), JsonArray), New JsonArray()).Select(Function(x) If(x?.ToString(), ""))
                               If Not tagIds.ContainsKey(old) Then
                                   Dim label = all("Tags").Where(Function(x) text(x, "Id") = old).Select(Function(x) text(x, "Label")).FirstOrDefault()
                                   If String.IsNullOrEmpty(label) Then Continue For
                                   tagIds(old) = If(Find(c, "Tags", "Label", label), Put(c, "Tags", New Dictionary(Of String, Object) From {{"Label", label}}, Nothing))
                               End If
                               ids.Add(tagIds(old))
                           Next
                           Return "[" & String.Join(", ", ids.Distinct()) & "]"
                       End Function
            For Each r In all("Indexers").Where(Function(x) text(x, "Name") <> "" AndAlso text(x, "Implementation") <> "")
                Dim row As New Dictionary(Of String, Object)(r, StringComparer.OrdinalIgnoreCase)
                Dim profile = all("AppSyncProfiles").FirstOrDefault(Function(x) text(x, "Id") = text(r, "AppProfileId"))
                Dim p As Long?
                If profile IsNot Nothing AndAlso text(profile, "Name") <> "" Then p = If(Find(c, "AppSyncProfiles", "Name", text(profile, "Name")), Put(c, "AppSyncProfiles", profile, Nothing))
                row("AppProfileId") = If(p, CLng(If(Run(c, "SELECT MIN(""Id"") FROM ""AppSyncProfiles"""), 1L)))
                row("Tags") = tags(r)
                Dim id = Find(c, "Indexers", "Name", text(r, "Name"))
                ' Download clients are not in the file: a new indexer uses the usual one, an old one keeps its own.
                If id.HasValue Then row.Remove("DownloadClientId") Else row("DownloadClientId") = 0L
                Dim now = Put(c, "Indexers", row, id)
                If id.HasValue Then replaced += 1 Else added += 1
                If Columns(c, "IndexerStatus").Count > 0 Then Run(c, "DELETE FROM ""IndexerStatus"" WHERE ""ProviderId"" = $0", now.ToString(Globalization.CultureInfo.InvariantCulture))
            Next
            ' FlareSolverr and the like, without which some indexers do not answer.
            For Each r In all("IndexerProxies").Where(Function(x) text(x, "Name") <> "" AndAlso text(x, "Implementation") <> "")
                Dim row As New Dictionary(Of String, Object)(r, StringComparer.OrdinalIgnoreCase)
                row("Tags") = tags(r)
                Put(c, "IndexerProxies", row, Find(c, "IndexerProxies", "Name", text(r, "Name")))
            Next
            tx.Commit()
        End Using
        Return (added, replaced)
    End Function

    Private Shared Function Find(c As SqliteConnection, table As String, column As String, value As String) As Long?
        Dim r = Run(c, $"SELECT ""Id"" FROM ""{table}"" WHERE lower(""{column}"") = lower($0) ORDER BY ""{column}"" = $0 DESC LIMIT 1", value)
        Return If(TypeOf r Is Long, CLng(r), CType(Nothing, Long?))
    End Function

    ''' <summary>Writes the columns that this Prowlarr knows. Returns the number of the row.</summary>
    Private Shared Function Put(c As SqliteConnection, table As String, row As Dictionary(Of String, Object), id As Long?) As Long
        Dim names As New List(Of String), values As New List(Of Object)
        For Each k In Columns(c, table)
            If k.Name.Equals("Id", StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim v As Object = Nothing
            If Not row.TryGetValue(k.Name, v) AndAlso (id.HasValue OrElse Not k.Must) Then Continue For
            If v Is Nothing AndAlso k.Must Then v = If(k.Type = "INTEGER", CObj(0L), If(k.Type = "DATETIME", Date.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") & "Z", ""))
            names.Add(k.Name) : values.Add(If(v, DBNull.Value))
        Next
        Using q = c.CreateCommand()
            For i = 0 To values.Count - 1
                q.Parameters.AddWithValue("$" & i, values(i))
            Next
            If id.HasValue Then
                q.CommandText = $"UPDATE ""{table}"" SET " & String.Join(", ", names.Select(Function(n, i) $"""{n}"" = ${i}")) & " WHERE ""Id"" = " & id.Value.ToString(Globalization.CultureInfo.InvariantCulture)
                q.ExecuteNonQuery()
                Return id.Value
            End If
            q.CommandText = $"INSERT INTO ""{table}"" (" & String.Join(", ", names.Select(Function(n) $"""{n}""")) & ") VALUES (" & String.Join(", ", names.Select(Function(n, i) "$" & i)) & "); SELECT last_insert_rowid()"
            Return CLng(q.ExecuteScalar())
        End Using
    End Function
End Class
