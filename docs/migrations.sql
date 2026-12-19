IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    CREATE TABLE [Photos] (
        [Id] int NOT NULL IDENTITY,
        [StorageId] uniqueidentifier NOT NULL,
        [FileName] nvarchar(200) NOT NULL,
        [Description] nvarchar(1000) COLLATE Latin1_General_100_CI_AS_SC NOT NULL,
        [DescriptionConfidence] float NULL,
        [UploadedAt] datetimeoffset NOT NULL,
        [Provider] nvarchar(20) NOT NULL,
        [MimeType] nvarchar(20) NOT NULL,
        [ImageBytes] varbinary(max) NOT NULL,
        [DemoKey] nvarchar(100) NULL,
        CONSTRAINT [PK_Photos] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_Photo_Confidence] CHECK ([DescriptionConfidence] BETWEEN 0 AND 1)
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    CREATE TABLE [PhotoTags] (
        [Id] int NOT NULL IDENTITY,
        [PhotoId] int NOT NULL,
        [Name] nvarchar(80) COLLATE Latin1_General_100_CI_AS_SC NOT NULL,
        [Confidence] float NOT NULL,
        CONSTRAINT [PK_PhotoTags] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_PhotoTag_Confidence] CHECK ([Confidence] BETWEEN 0 AND 1),
        CONSTRAINT [FK_PhotoTags_Photos_PhotoId] FOREIGN KEY ([PhotoId]) REFERENCES [Photos] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Photos_DemoKey] ON [Photos] ([DemoKey]) WHERE [DemoKey] IS NOT NULL');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Photos_StorageId] ON [Photos] ([StorageId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    CREATE INDEX [IX_Photos_UploadedAt] ON [Photos] ([UploadedAt]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PhotoTags_Name_PhotoId] ON [PhotoTags] ([Name], [PhotoId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    CREATE INDEX [IX_PhotoTags_PhotoId] ON [PhotoTags] ([PhotoId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219164259_InitialGallery'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261219164259_InitialGallery', N'8.0.29');
END;
GO

COMMIT;
GO
