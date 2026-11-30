-- ============================================================================
-- Migration: chapter insert / reorder / delete (recoverable) and unnumbered
-- chapters.  Safe to run more than once: a second run changes nothing.
--
-- Run in SSMS against the Seonyx database, on Mort first.
-- PRODUCTION: back up the database first, then run this, THEN push main.
-- (The new code reads Chapters.DeletedDate; without the column the book
-- editor fails.)
--
-- What it does, in one transaction:
--   1. Stops, changing nothing, if any book has two chapters with the same
--      BookmlChapterId (ignoring case, deleted chapters included) and lists
--      them.
--   2. Adds Chapters.DeletedDate (NULL = live) if missing.
--   3. Drops any unique constraint / index on Chapters that includes
--      ChapterNumber (UQ_Chapter_Per_Book): deleted and unnumbered chapters
--      share numbers; the application keeps live numbers 1..n.
--   4. Gives every chapter without an id one, by the rule the application
--      uses (ChapterService.NewChapterId): CH{n:D2} from its number when no
--      chapter in the book has that id, otherwise one past the highest CHnn
--      id in the book. Numbered chapters are done first, in number order;
--      unnumbered chapters then take the next free number. Lists what it
--      assigned.
--   5. Lists any paragraph (working copy or draft history) in ANOTHER
--      chapter of the same book whose pid prefix equals an id assigned in
--      step 4. Report only: no pid is changed.
--   6. Adds a unique index on (BookProjectID, BookmlChapterId) where
--      BookmlChapterId is not null, if missing.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;

-- ---------------------------------------------------------------------------
-- 1. Duplicate ids: stop if any.
-- ---------------------------------------------------------------------------
IF EXISTS (
    SELECT 1
    FROM Chapters
    WHERE BookmlChapterId IS NOT NULL AND LTRIM(RTRIM(BookmlChapterId)) <> ''
    GROUP BY BookProjectID, UPPER(LTRIM(RTRIM(BookmlChapterId)))
    HAVING COUNT(*) > 1)
BEGIN
    PRINT 'STOPPED: some books have two or more chapters with the same chapter id.';
    PRINT 'Nothing has been changed. The chapters are listed in the Results tab.';

    SELECT c.BookProjectID, p.ProjectName,
           UPPER(LTRIM(RTRIM(c.BookmlChapterId))) AS DuplicateId,
           c.ChapterID, c.ChapterNumber, c.SortOrder, c.ChapterTitle,
           (SELECT COUNT(*) FROM Paragraphs pa WHERE pa.ChapterID = c.ChapterID) AS Paragraphs
    FROM Chapters c
    JOIN BookProjects p ON p.BookProjectID = c.BookProjectID
    WHERE EXISTS (
        SELECT 1 FROM Chapters d
        WHERE d.BookProjectID = c.BookProjectID
          AND d.ChapterID <> c.ChapterID
          AND d.BookmlChapterId IS NOT NULL
          AND UPPER(LTRIM(RTRIM(d.BookmlChapterId))) = UPPER(LTRIM(RTRIM(c.BookmlChapterId))))
    ORDER BY c.BookProjectID, DuplicateId, c.ChapterID;

    ROLLBACK TRANSACTION;
    RAISERROR('Duplicate chapter ids found: migration stopped, nothing changed.', 16, 1);
    RETURN;
END
PRINT '1. Duplicate chapter ids: none.';

-- ---------------------------------------------------------------------------
-- 2. DeletedDate column.
-- ---------------------------------------------------------------------------
IF COL_LENGTH('Chapters', 'DeletedDate') IS NULL
BEGIN
    ALTER TABLE Chapters ADD DeletedDate DATETIME NULL;
    PRINT '2. Added Chapters.DeletedDate.';
END
ELSE
    PRINT '2. Chapters.DeletedDate already exists.';

-- ---------------------------------------------------------------------------
-- 3. Drop unique constraints / indexes on Chapters that include ChapterNumber.
-- ---------------------------------------------------------------------------
DECLARE @dropName SYSNAME, @isConstraint BIT, @sql NVARCHAR(MAX), @dropped INT = 0;
DECLARE dropCursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT i.name, i.is_unique_constraint
    FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID('Chapters')
      AND i.is_unique = 1
      AND i.is_primary_key = 0
      AND EXISTS (
          SELECT 1 FROM sys.index_columns ic
          JOIN sys.columns col ON col.object_id = ic.object_id AND col.column_id = ic.column_id
          WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND col.name = 'ChapterNumber');
OPEN dropCursor;
FETCH NEXT FROM dropCursor INTO @dropName, @isConstraint;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF @isConstraint = 1
        SET @sql = N'ALTER TABLE Chapters DROP CONSTRAINT ' + QUOTENAME(@dropName) + N';';
    ELSE
        SET @sql = N'DROP INDEX ' + QUOTENAME(@dropName) + N' ON Chapters;';
    EXEC sp_executesql @sql;
    PRINT '3. Dropped ' + @dropName + ' (unique on ChapterNumber).';
    SET @dropped = @dropped + 1;
    FETCH NEXT FROM dropCursor INTO @dropName, @isConstraint;
END
CLOSE dropCursor;
DEALLOCATE dropCursor;
IF @dropped = 0 PRINT '3. No unique constraint on ChapterNumber to drop.';

-- ---------------------------------------------------------------------------
-- 4. Give every chapter without an id one.
-- ---------------------------------------------------------------------------
CREATE TABLE #Assigned (ChapterID INT PRIMARY KEY, BookProjectID INT, NewId NVARCHAR(50));

DECLARE @chapterId INT, @projectId INT, @number INT, @newId NVARCHAR(50), @next INT;
DECLARE idCursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT ChapterID, BookProjectID, ChapterNumber
    FROM Chapters
    WHERE BookmlChapterId IS NULL OR LTRIM(RTRIM(BookmlChapterId)) = ''
    ORDER BY BookProjectID,
             CASE WHEN ChapterNumber > 0 THEN 0 ELSE 1 END,
             CASE WHEN ChapterNumber > 0 THEN ChapterNumber ELSE SortOrder END,
             ChapterID;
OPEN idCursor;
FETCH NEXT FROM idCursor INTO @chapterId, @projectId, @number;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @newId = NULL;
    IF @number > 0
    BEGIN
        SET @newId = 'CH' + CASE WHEN @number < 10 THEN '0' ELSE '' END + CAST(@number AS NVARCHAR(10));
        IF EXISTS (SELECT 1 FROM Chapters
                   WHERE BookProjectID = @projectId AND BookmlChapterId IS NOT NULL
                     AND UPPER(LTRIM(RTRIM(BookmlChapterId))) = @newId)
            SET @newId = NULL;
    END

    IF @newId IS NULL
    BEGIN
        SELECT @next = ISNULL(MAX(CAST(SUBSTRING(LTRIM(RTRIM(BookmlChapterId)), 3, 9) AS INT)), 0) + 1
        FROM Chapters
        WHERE BookProjectID = @projectId
          AND LTRIM(RTRIM(BookmlChapterId)) LIKE 'CH[0-9]%'
          AND LEN(LTRIM(RTRIM(BookmlChapterId))) BETWEEN 3 AND 11
          AND SUBSTRING(LTRIM(RTRIM(BookmlChapterId)), 3, 9) NOT LIKE '%[^0-9]%';

        SET @newId = 'CH' + CASE WHEN @next < 10 THEN '0' ELSE '' END + CAST(@next AS NVARCHAR(10));
        WHILE EXISTS (SELECT 1 FROM Chapters
                      WHERE BookProjectID = @projectId AND BookmlChapterId IS NOT NULL
                        AND UPPER(LTRIM(RTRIM(BookmlChapterId))) = @newId)
        BEGIN
            SET @next = @next + 1;
            SET @newId = 'CH' + CASE WHEN @next < 10 THEN '0' ELSE '' END + CAST(@next AS NVARCHAR(10));
        END
    END

    UPDATE Chapters SET BookmlChapterId = @newId WHERE ChapterID = @chapterId;
    INSERT INTO #Assigned (ChapterID, BookProjectID, NewId) VALUES (@chapterId, @projectId, @newId);

    FETCH NEXT FROM idCursor INTO @chapterId, @projectId, @number;
END
CLOSE idCursor;
DEALLOCATE idCursor;

DECLARE @assignedCount INT = (SELECT COUNT(*) FROM #Assigned);
PRINT '4. Chapters given an id: ' + CAST(@assignedCount AS VARCHAR(10)) + '.';
IF @assignedCount > 0
    SELECT 'Assigned ids' AS [Report], a.BookProjectID, p.ProjectName, a.ChapterID,
           c.ChapterNumber, c.ChapterTitle, a.NewId
    FROM #Assigned a
    JOIN Chapters c ON c.ChapterID = a.ChapterID
    JOIN BookProjects p ON p.BookProjectID = a.BookProjectID
    ORDER BY a.BookProjectID, a.NewId;

-- ---------------------------------------------------------------------------
-- 5. Pid-prefix check (report only).
-- ---------------------------------------------------------------------------
SELECT x.Source, a.BookProjectID, a.ChapterID AS AssignedChapterID, a.NewId,
       x.ChapterID AS OtherChapterID, x.Pid
INTO #PrefixConflicts
FROM #Assigned a
JOIN (
    SELECT 'Paragraphs' AS Source, ch.BookProjectID, pa.ChapterID, pa.UniqueID AS Pid
    FROM Paragraphs pa JOIN Chapters ch ON ch.ChapterID = pa.ChapterID
    UNION ALL
    SELECT 'ParagraphVersions', ch.BookProjectID, pv.ChapterID, pv.Pid
    FROM ParagraphVersions pv JOIN Chapters ch ON ch.ChapterID = pv.ChapterID
) x ON x.BookProjectID = a.BookProjectID
   AND x.ChapterID <> a.ChapterID
   AND UPPER(LEFT(x.Pid, CHARINDEX('-', x.Pid + '-') - 1)) = UPPER(a.NewId);

DECLARE @conflicts INT = (SELECT COUNT(*) FROM #PrefixConflicts);
IF @conflicts = 0
    PRINT '5. Pid-prefix check: no paragraph in another chapter uses an assigned id as its prefix.';
ELSE
BEGIN
    PRINT '5. Pid-prefix check: ' + CAST(@conflicts AS VARCHAR(10)) + ' pid(s) in other chapters start with an id assigned above (listed in Results; no pids changed).';
    SELECT 'Pid prefix matches another chapter''s new id' AS [Report], * FROM #PrefixConflicts
    ORDER BY BookProjectID, NewId, Source, Pid;
END

-- ---------------------------------------------------------------------------
-- 6. Unique chapter id per book.
-- ---------------------------------------------------------------------------
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID('Chapters') AND name = 'UX_Chapters_Book_BookmlChapterId')
BEGIN
    CREATE UNIQUE INDEX UX_Chapters_Book_BookmlChapterId
        ON Chapters (BookProjectID, BookmlChapterId)
        WHERE BookmlChapterId IS NOT NULL;
    PRINT '6. Added unique index UX_Chapters_Book_BookmlChapterId.';
END
ELSE
    PRINT '6. Unique index UX_Chapters_Book_BookmlChapterId already exists.';

DROP TABLE #PrefixConflicts;
DROP TABLE #Assigned;

COMMIT TRANSACTION;
PRINT 'Migration complete.';
GO
