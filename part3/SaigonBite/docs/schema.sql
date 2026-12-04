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
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [Brands] (
        [BrandId] int NOT NULL IDENTITY,
        [Name] nvarchar(120) NOT NULL,
        [Active] bit NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_Brands] PRIMARY KEY ([BrandId])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [Categories] (
        [CategoryId] int NOT NULL IDENTITY,
        [Name] nvarchar(80) NOT NULL,
        [Active] bit NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_Categories] PRIMARY KEY ([CategoryId])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [Hubs] (
        [HubId] int NOT NULL IDENTITY,
        [Name] nvarchar(120) NOT NULL,
        [Address] nvarchar(255) NOT NULL,
        [Latitude] float NOT NULL,
        [Longitude] float NOT NULL,
        [Capacity] int NOT NULL,
        [Active] bit NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_Hubs] PRIMARY KEY ([HubId]),
        CONSTRAINT [CK_Hub_Capacity_Positive] CHECK ([Capacity] > 0)
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [Settings] (
        [Key] nvarchar(60) NOT NULL,
        [Value] nvarchar(200) NOT NULL,
        CONSTRAINT [PK_Settings] PRIMARY KEY ([Key])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [UserId] int NOT NULL IDENTITY,
        [Role] nvarchar(20) NOT NULL,
        [DisplayName] nvarchar(120) NOT NULL,
        [PasswordHash] nvarchar(255) NOT NULL,
        [Active] bit NOT NULL,
        [CreatedAtUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([UserId])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [Vouchers] (
        [VoucherId] int NOT NULL IDENTITY,
        [Code] nvarchar(40) NOT NULL,
        [Type] nvarchar(10) NOT NULL,
        [Value] decimal(18,2) NOT NULL,
        [MaxDiscount] decimal(18,2) NULL,
        [MinSubtotal] decimal(18,2) NOT NULL,
        [ValidFrom] datetimeoffset NOT NULL,
        [ValidTo] datetimeoffset NOT NULL,
        [Active] bit NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_Vouchers] PRIMARY KEY ([VoucherId])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [MenuItems] (
        [ItemId] int NOT NULL IDENTITY,
        [BrandId] int NOT NULL,
        [CategoryId] int NOT NULL,
        [Name] nvarchar(160) NOT NULL,
        [Price] decimal(18,2) NOT NULL,
        [Available] bit NOT NULL,
        [Active] bit NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_MenuItems] PRIMARY KEY ([ItemId]),
        CONSTRAINT [CK_MenuItem_Price_Positive] CHECK ([Price] > 0),
        CONSTRAINT [FK_MenuItems_Brands_BrandId] FOREIGN KEY ([BrandId]) REFERENCES [Brands] ([BrandId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MenuItems_Categories_CategoryId] FOREIGN KEY ([CategoryId]) REFERENCES [Categories] ([CategoryId]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [HubBrands] (
        [HubId] int NOT NULL,
        [BrandId] int NOT NULL,
        CONSTRAINT [PK_HubBrands] PRIMARY KEY ([HubId], [BrandId]),
        CONSTRAINT [FK_HubBrands_Brands_BrandId] FOREIGN KEY ([BrandId]) REFERENCES [Brands] ([BrandId]) ON DELETE CASCADE,
        CONSTRAINT [FK_HubBrands_Hubs_HubId] FOREIGN KEY ([HubId]) REFERENCES [Hubs] ([HubId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [LocalProfiles] (
        [UserId] int NOT NULL,
        [Phone] nvarchar(10) NOT NULL,
        [OtpVerified] bit NOT NULL,
        CONSTRAINT [PK_LocalProfiles] PRIMARY KEY ([UserId]),
        CONSTRAINT [FK_LocalProfiles_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [StaffHubAssignments] (
        [UserId] int NOT NULL,
        [HubId] int NOT NULL,
        CONSTRAINT [PK_StaffHubAssignments] PRIMARY KEY ([UserId]),
        CONSTRAINT [FK_StaffHubAssignments_Hubs_HubId] FOREIGN KEY ([HubId]) REFERENCES [Hubs] ([HubId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_StaffHubAssignments_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [TouristProfiles] (
        [UserId] int NOT NULL,
        [PassportNo] nvarchar(9) NOT NULL,
        [Nationality] nvarchar(60) NOT NULL,
        [Email] nvarchar(254) NOT NULL,
        [EmailVerified] bit NOT NULL,
        [HotelName] nvarchar(max) NULL,
        [Room] nvarchar(max) NULL,
        CONSTRAINT [PK_TouristProfiles] PRIMARY KEY ([UserId]),
        CONSTRAINT [FK_TouristProfiles_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [Orders] (
        [OrderId] int NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [HubId] int NOT NULL,
        [ShipperId] int NULL,
        [VoucherId] int NULL,
        [Status] nvarchar(20) NOT NULL,
        [PaymentMethod] nvarchar(10) NOT NULL,
        [DeliveryAddress] nvarchar(300) NOT NULL,
        [DistanceKm] decimal(18,2) NOT NULL,
        [Subtotal] decimal(18,2) NOT NULL,
        [QuietKitchen] decimal(18,2) NOT NULL,
        [VoucherDiscount] decimal(18,2) NOT NULL,
        [FoodTotal] decimal(18,2) NOT NULL,
        [DeliveryFee] decimal(18,2) NOT NULL,
        [RushSurcharge] decimal(18,2) NOT NULL,
        [RainSurcharge] decimal(18,2) NOT NULL,
        [RawTotal] decimal(18,2) NOT NULL,
        [Total] decimal(18,2) NOT NULL,
        [CodCollected] bit NOT NULL,
        [IdempotencyKey] nvarchar(64) NOT NULL,
        [CreatedAtUtc] datetime2 NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_Orders] PRIMARY KEY ([OrderId]),
        CONSTRAINT [FK_Orders_Hubs_HubId] FOREIGN KEY ([HubId]) REFERENCES [Hubs] ([HubId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Orders_Users_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Orders_Users_ShipperId] FOREIGN KEY ([ShipperId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Orders_Vouchers_VoucherId] FOREIGN KEY ([VoucherId]) REFERENCES [Vouchers] ([VoucherId]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [MenuItemPrices] (
        [PriceId] int NOT NULL IDENTITY,
        [ItemId] int NOT NULL,
        [Price] decimal(18,2) NOT NULL,
        [ValidFromUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_MenuItemPrices] PRIMARY KEY ([PriceId]),
        CONSTRAINT [FK_MenuItemPrices_MenuItems_ItemId] FOREIGN KEY ([ItemId]) REFERENCES [MenuItems] ([ItemId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [OrderLines] (
        [OrderId] int NOT NULL,
        [LineNo] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(160) NOT NULL,
        [BrandName] nvarchar(120) NOT NULL,
        [CategoryAtSale] nvarchar(80) NOT NULL,
        [Quantity] int NOT NULL,
        [UnitPrice] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_OrderLines] PRIMARY KEY ([OrderId], [LineNo]),
        CONSTRAINT [CK_OrderLine_Quantity] CHECK ([Quantity] BETWEEN 1 AND 20),
        CONSTRAINT [FK_OrderLines_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [PaymentTransactions] (
        [TxnId] int NOT NULL IDENTITY,
        [OrderId] int NOT NULL,
        [Method] nvarchar(10) NOT NULL,
        [Kind] nvarchar(12) NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [Currency] nvarchar(3) NOT NULL,
        [ChargedAmount] decimal(18,2) NULL,
        [FxRate] decimal(18,6) NULL,
        [Succeeded] bit NOT NULL,
        [ExternalReference] nvarchar(max) NULL,
        [IdempotencyKey] nvarchar(80) NOT NULL,
        [CreatedAtUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_PaymentTransactions] PRIMARY KEY ([TxnId]),
        CONSTRAINT [FK_PaymentTransactions_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [PriceSnapshots] (
        [OrderId] int NOT NULL,
        [PlacedAt] datetimeoffset NOT NULL,
        [ActiveOrders] int NOT NULL,
        [Capacity] int NOT NULL,
        [HeavyRain] bit NOT NULL,
        [DistanceKm] decimal(18,2) NOT NULL,
        [MenuVersionUtc] datetime2 NOT NULL,
        [VoucherCode] nvarchar(40) NULL,
        [VoucherType] nvarchar(10) NULL,
        [VoucherValue] decimal(18,2) NULL,
        [VoucherMaxDiscount] decimal(18,2) NULL,
        [VoucherMinSubtotal] decimal(18,2) NULL,
        CONSTRAINT [PK_PriceSnapshots] PRIMARY KEY ([OrderId]),
        CONSTRAINT [FK_PriceSnapshots_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE TABLE [StateHistory] (
        [EventId] int NOT NULL IDENTITY,
        [OrderId] int NOT NULL,
        [ActorId] int NOT NULL,
        [ActorRole] nvarchar(20) NOT NULL,
        [From] nvarchar(20) NOT NULL,
        [To] nvarchar(20) NOT NULL,
        [AtUtc] datetime2 NOT NULL,
        [Reason] nvarchar(300) NULL,
        CONSTRAINT [PK_StateHistory] PRIMARY KEY ([EventId]),
        CONSTRAINT [FK_StateHistory_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Brands_Name] ON [Brands] ([Name]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Categories_Name] ON [Categories] ([Name]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_HubBrands_BrandId] ON [HubBrands] ([BrandId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_LocalProfiles_Phone] ON [LocalProfiles] ([Phone]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_MenuItemPrices_ItemId_ValidFromUtc] ON [MenuItemPrices] ([ItemId], [ValidFromUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MenuItems_BrandId_Name] ON [MenuItems] ([BrandId], [Name]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_MenuItems_CategoryId] ON [MenuItems] ([CategoryId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Orders_CreatedAtUtc] ON [Orders] ([CreatedAtUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Orders_CustomerId] ON [Orders] ([CustomerId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Orders_HubId_Status] ON [Orders] ([HubId], [Status]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Orders_IdempotencyKey] ON [Orders] ([IdempotencyKey]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Orders_ShipperId] ON [Orders] ([ShipperId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Orders_VoucherId] ON [Orders] ([VoucherId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PaymentTransactions_IdempotencyKey] ON [PaymentTransactions] ([IdempotencyKey]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_PaymentTransactions_OrderId] ON [PaymentTransactions] ([OrderId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_StaffHubAssignments_HubId] ON [StaffHubAssignments] ([HubId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_StateHistory_OrderId_AtUtc] ON [StateHistory] ([OrderId], [AtUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_TouristProfiles_PassportNo] ON [TouristProfiles] ([PassportNo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Vouchers_Code] ON [Vouchers] ([Code]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127192500_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127192500_InitialCreate', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127195713_VoucherChecks'
)
BEGIN
    EXEC(N'ALTER TABLE [Vouchers] ADD CONSTRAINT [CK_Voucher_Dates] CHECK ([ValidTo] >= [ValidFrom])');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127195713_VoucherChecks'
)
BEGIN
    EXEC(N'ALTER TABLE [Vouchers] ADD CONSTRAINT [CK_Voucher_MinSubtotal] CHECK ([MinSubtotal] >= 0)');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127195713_VoucherChecks'
)
BEGIN
    EXEC(N'ALTER TABLE [Vouchers] ADD CONSTRAINT [CK_Voucher_Percent_Max] CHECK ([Type] <> ''Percent'' OR [Value] <= 100)');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127195713_VoucherChecks'
)
BEGIN
    EXEC(N'ALTER TABLE [Vouchers] ADD CONSTRAINT [CK_Voucher_Value_Positive] CHECK ([Value] > 0)');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127195713_VoucherChecks'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127195713_VoucherChecks', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [OrderLines] DROP CONSTRAINT [FK_OrderLines_Orders_OrderId];
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [PaymentTransactions] DROP CONSTRAINT [FK_PaymentTransactions_Orders_OrderId];
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [PriceSnapshots] DROP CONSTRAINT [FK_PriceSnapshots_Orders_OrderId];
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [StateHistory] DROP CONSTRAINT [FK_StateHistory_Orders_OrderId];
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    DROP INDEX [IX_Orders_ShipperId] ON [Orders];
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    CREATE INDEX [IX_StateHistory_ActorId] ON [StateHistory] ([ActorId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_Orders_Shipper_OneOutForDelivery] ON [Orders] ([ShipperId]) WHERE [ShipperId] IS NOT NULL AND [Status] = ''OutForDelivery''');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    CREATE INDEX [IX_OrderLines_ItemId] ON [OrderLines] ([ItemId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    EXEC(N'ALTER TABLE [OrderLines] ADD CONSTRAINT [CK_OrderLine_UnitPrice] CHECK ([UnitPrice] > 0 AND [UnitPrice] = ROUND([UnitPrice], 0))');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [OrderLines] ADD CONSTRAINT [FK_OrderLines_MenuItems_ItemId] FOREIGN KEY ([ItemId]) REFERENCES [MenuItems] ([ItemId]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [OrderLines] ADD CONSTRAINT [FK_OrderLines_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [PaymentTransactions] ADD CONSTRAINT [FK_PaymentTransactions_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [PriceSnapshots] ADD CONSTRAINT [FK_PriceSnapshots_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [StateHistory] ADD CONSTRAINT [FK_StateHistory_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([OrderId]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    ALTER TABLE [StateHistory] ADD CONSTRAINT [FK_StateHistory_Users_ActorId] FOREIGN KEY ([ActorId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128030558_IntegrityConstraints'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261128030558_IntegrityConstraints', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128210649_CheckoutSnapshotsAndRefundLinks'
)
BEGIN
    ALTER TABLE [PaymentTransactions] ADD [RefundOfTxnId] int NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128210649_CheckoutSnapshotsAndRefundLinks'
)
BEGIN
    DECLARE @var0 sysname;
    SELECT @var0 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Orders]') AND [c].[name] = N'VoucherDiscount');
    IF @var0 IS NOT NULL EXEC(N'ALTER TABLE [Orders] DROP CONSTRAINT [' + @var0 + '];');
    ALTER TABLE [Orders] ALTER COLUMN [VoucherDiscount] decimal(23,5) NOT NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128210649_CheckoutSnapshotsAndRefundLinks'
)
BEGIN
    DECLARE @var1 sysname;
    SELECT @var1 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Orders]') AND [c].[name] = N'RawTotal');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [Orders] DROP CONSTRAINT [' + @var1 + '];');
    ALTER TABLE [Orders] ALTER COLUMN [RawTotal] decimal(23,5) NOT NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128210649_CheckoutSnapshotsAndRefundLinks'
)
BEGIN
    DECLARE @var2 sysname;
    SELECT @var2 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Orders]') AND [c].[name] = N'FoodTotal');
    IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [Orders] DROP CONSTRAINT [' + @var2 + '];');
    ALTER TABLE [Orders] ALTER COLUMN [FoodTotal] decimal(23,5) NOT NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128210649_CheckoutSnapshotsAndRefundLinks'
)
BEGIN
    CREATE INDEX [IX_PaymentTransactions_RefundOfTxnId] ON [PaymentTransactions] ([RefundOfTxnId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128210649_CheckoutSnapshotsAndRefundLinks'
)
BEGIN
    ALTER TABLE [PaymentTransactions] ADD CONSTRAINT [FK_PaymentTransactions_PaymentTransactions_RefundOfTxnId] FOREIGN KEY ([RefundOfTxnId]) REFERENCES [PaymentTransactions] ([TxnId]) ON DELETE NO ACTION;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128210649_CheckoutSnapshotsAndRefundLinks'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261128210649_CheckoutSnapshotsAndRefundLinks', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128212228_AccountVerificationAndSessions'
)
BEGIN
    ALTER TABLE [Users] ADD [RowVersion] rowversion NOT NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128212228_AccountVerificationAndSessions'
)
BEGIN
    ALTER TABLE [Users] ADD [SessionVersion] uniqueidentifier NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128212228_AccountVerificationAndSessions'
)
BEGIN
    CREATE TABLE [RegistrationChallenges] (
        [ChallengeId] uniqueidentifier NOT NULL,
        [DraftJson] nvarchar(max) NOT NULL,
        [CodeHash] nvarchar(255) NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [AttemptsRemaining] int NOT NULL,
        CONSTRAINT [PK_RegistrationChallenges] PRIMARY KEY ([ChallengeId])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128212228_AccountVerificationAndSessions'
)
BEGIN
    CREATE INDEX [IX_RegistrationChallenges_ExpiresAt] ON [RegistrationChallenges] ([ExpiresAt]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128212228_AccountVerificationAndSessions'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261128212228_AccountVerificationAndSessions', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129033504_OrderDeliveryPin'
)
BEGIN
    ALTER TABLE [Orders] ADD [DeliveryLatitude] float NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129033504_OrderDeliveryPin'
)
BEGIN
    ALTER TABLE [Orders] ADD [DeliveryLongitude] float NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129033504_OrderDeliveryPin'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261129033504_OrderDeliveryPin', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalApprovalUrl] nvarchar(2048) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalAttemptId] uniqueidentifier NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalCaptureStartedAt] datetimeoffset NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalRefundStartedAt] datetimeoffset NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalRefundTarget] nvarchar(max) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalRemoteOrderId] nvarchar(64) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalUsd] decimal(18,2) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    ALTER TABLE [Orders] ADD [PayPalVndPerUsd] decimal(18,6) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129035706_PayPalSandboxCheckout'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261129035706_PayPalSandboxCheckout', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129053921_MenuItemPresentation'
)
BEGIN
    ALTER TABLE [OrderLines] ADD [ItemNameEn] nvarchar(160) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129053921_MenuItemPresentation'
)
BEGIN
    ALTER TABLE [MenuItems] ADD [Description] nvarchar(500) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129053921_MenuItemPresentation'
)
BEGIN
    ALTER TABLE [MenuItems] ADD [DescriptionEn] nvarchar(500) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129053921_MenuItemPresentation'
)
BEGIN
    ALTER TABLE [MenuItems] ADD [NameEn] nvarchar(160) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129053921_MenuItemPresentation'
)
BEGIN
    ALTER TABLE [MenuItems] ADD [PhotoPath] nvarchar(180) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129053921_MenuItemPresentation'
)
BEGIN
    UPDATE item
    SET item.PhotoPath = seed.PhotoPath,
        item.Description = seed.Description,
        item.DescriptionEn = seed.DescriptionEn
    FROM dbo.MenuItems AS item
    JOIN dbo.Brands AS brand ON brand.BrandId = item.BrandId
    JOIN (VALUES
    (N'Green Bowl', N'Cơm tấm sườn nướng', N'images/menu/comtam.jpg', N'Sườn cốt lết nướng than, mỡ hành, đồ chua, nước mắm kẹo', N'Charcoal pork chop, scallion oil, pickles, sweet fish sauce'),
    (N'Green Bowl', N'Cơm gà xối mỡ', N'images/menu/comga.jpg', N'Đùi gà chiên giòn, cơm chiên tỏi, sốt mắm gừng', N'Crispy chicken thigh, garlic rice, ginger fish sauce'),
    (N'Pho Express', N'Phở bò tái nạm', N'images/menu/pho.jpg', N'Nước dùng hầm xương 12 giờ, bánh phở tươi', N'12-hour bone broth, fresh rice noodles'),
    (N'Pho Express', N'Bún bò Huế đặc biệt', N'images/menu/bunbo.jpg', N'Bắp bò, chả cua, giò heo, sả ớt Huế', N'Beef shank, crab cake, pork knuckle, lemongrass chili'),
    (N'Green Bowl', N'Bún thịt nướng chả giò', N'images/menu/bunthitnuong.jpg', N'Thịt nướng sả, chả giò, rau sống, mỡ hành', N'Lemongrass pork, spring roll, herbs, scallion oil'),
    (N'Banh Mi Corner', N'Bánh mì thịt nướng', N'images/menu/banhmi.jpg', N'Bánh mì giòn, pa-tê, thịt nướng, đồ chua, ngò', N'Crispy baguette, pâté, grilled pork, pickles, cilantro'),
    (N'Banh Mi Corner', N'Gỏi cuốn tôm thịt (3 cuốn)', N'images/menu/goicuon.jpg', N'Tôm, thịt luộc, bún, rau thơm, tương đậu phộng', N'Shrimp, pork, vermicelli, herbs, peanut sauce'),
    (N'Pho Express', N'Trà sen đá', N'images/menu/trada.jpg', N'Trà ướp sen Tây Hồ, ít đường', N'Lotus-scented tea, lightly sweetened'),
    (N'Banh Mi Corner', N'Cà phê sữa đá', N'images/menu/caphe.jpg', N'Phin Robusta Buôn Ma Thuột, sữa đặc', N'Robusta drip, condensed milk'),
    (N'Pho Express', N'Chè bà ba', N'images/menu/che.jpg', N'Khoai, đậu xanh, nước cốt dừa', N'Sweet potato, mung bean, coconut milk'),
    (N'Banh Mi Corner', N'Com Tam Suon', N'images/menu/comtam.jpg', NULL, NULL),
    (N'Pho Express', N'Pho Bo Tai', N'images/menu/pho.jpg', NULL, NULL),
    (N'Pho Express', N'Bun Bo Hue', N'images/menu/bunbo.jpg', NULL, NULL),
    (N'Banh Mi Corner', N'Banh Mi Thit Nuong', N'images/menu/banhmi.jpg', NULL, NULL),
    (N'Pho Express', N'Iced Tea', N'images/menu/trada.jpg', NULL, NULL),
    (N'Banh Mi Corner', N'Vietnamese Iced Coffee', N'images/menu/caphe.jpg', NULL, NULL)
    ) AS seed(BrandName, DishName, PhotoPath, Description, DescriptionEn)
        ON seed.BrandName = brand.Name AND seed.DishName = item.Name;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129053921_MenuItemPresentation'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261129053921_MenuItemPresentation', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129061119_StateHistoryAppendOnly'
)
BEGIN
    EXEC(N'CREATE TRIGGER [TR_StateHistory_AppendOnly] ON [StateHistory]
    AFTER UPDATE, DELETE
    AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51035, ''StateHistory is append-only: audit entries cannot be changed or deleted.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129061119_StateHistoryAppendOnly'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261129061119_StateHistoryAppendOnly', N'8.0.34');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204094803_PasswordResetChallenges'
)
BEGIN
    CREATE TABLE [PasswordResetChallenges] (
        [ChallengeId] uniqueidentifier NOT NULL,
        [UserId] int NOT NULL,
        [CodeHash] nvarchar(255) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [AttemptsRemaining] int NOT NULL,
        CONSTRAINT [PK_PasswordResetChallenges] PRIMARY KEY ([ChallengeId]),
        CONSTRAINT [CK_PasswordReset_Attempts] CHECK ([AttemptsRemaining] BETWEEN 0 AND 5),
        CONSTRAINT [FK_PasswordResetChallenges_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204094803_PasswordResetChallenges'
)
BEGIN
    CREATE INDEX [IX_PasswordResetChallenges_ExpiresAt] ON [PasswordResetChallenges] ([ExpiresAt]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204094803_PasswordResetChallenges'
)
BEGIN
    CREATE INDEX [IX_PasswordResetChallenges_UserId] ON [PasswordResetChallenges] ([UserId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261204094803_PasswordResetChallenges'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261204094803_PasswordResetChallenges', N'8.0.34');
END;
GO

COMMIT;
GO

