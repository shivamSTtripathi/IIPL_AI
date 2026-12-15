using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IIPL.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTeamsCommunication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "comm");

            migrationBuilder.CreateTable(
                name: "ChatConversations",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DirectKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    LastMessageId = table.Column<long>(type: "bigint", nullable: true),
                    LastMessageAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    LastMessagePreview = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatConversations_Employees_CreatedByEmployeeId",
                        column: x => x.CreatedByEmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatUserPresences",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ActiveConnectionCount = table.Column<int>(type: "int", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatUserPresences", x => x.Id);
                    table.CheckConstraint("CK_ChatUserPresences_Count", "[ActiveConnectionCount] >= 0");
                    table.ForeignKey(
                        name: "FK_ChatUserPresences_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationAuditLogs",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OccurredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ActorUserId = table.Column<int>(type: "int", nullable: false),
                    ActorUserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Action = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    TargetConversationId = table.Column<int>(type: "int", nullable: true),
                    TargetMessageId = table.Column<long>(type: "bigint", nullable: true),
                    TargetAttachmentId = table.Column<long>(type: "bigint", nullable: true),
                    DetailsJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    IpAddress = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    UserAgent = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationAuditLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ChatConversationMembers",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    JoinedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    LeftAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    IsPinned = table.Column<bool>(type: "bit", nullable: false),
                    IsMuted = table.Column<bool>(type: "bit", nullable: false),
                    LastReadMessageId = table.Column<long>(type: "bigint", nullable: true),
                    LastReadAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatConversationMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatConversationMembers_ChatConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "comm",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatConversationMembers_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatGroupSettings",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    OnlyAdminsCanPost = table.Column<bool>(type: "bit", nullable: false),
                    OnlyAdminsCanAddMembers = table.Column<bool>(type: "bit", nullable: false),
                    AllowFileSharing = table.Column<bool>(type: "bit", nullable: false),
                    RetentionDaysOverride = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatGroupSettings", x => x.Id);
                    table.CheckConstraint("CK_ChatGroupSettings_Retention", "[RetentionDaysOverride] IS NULL OR [RetentionDaysOverride] > 0");
                    table.ForeignKey(
                        name: "FK_ChatGroupSettings_ChatConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "comm",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatMessages",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    SenderEmployeeId = table.Column<int>(type: "int", nullable: false),
                    ReplyToMessageId = table.Column<long>(type: "bigint", nullable: true),
                    ForwardedFromMessageId = table.Column<long>(type: "bigint", nullable: true),
                    MessageType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    IsEdited = table.Column<bool>(type: "bit", nullable: false),
                    EditedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    IsFlagged = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatMessages_ChatConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "comm",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessages_ChatMessages_ForwardedFromMessageId",
                        column: x => x.ForwardedFromMessageId,
                        principalSchema: "comm",
                        principalTable: "ChatMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessages_ChatMessages_ReplyToMessageId",
                        column: x => x.ReplyToMessageId,
                        principalSchema: "comm",
                        principalTable: "ChatMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessages_Employees_SenderEmployeeId",
                        column: x => x.SenderEmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatMessageAttachments",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MessageId = table.Column<long>(type: "bigint", nullable: false),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    UploadedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    OriginalFileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    FileExtension = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256Hash = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ScanStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatMessageAttachments", x => x.Id);
                    table.CheckConstraint("CK_ChatMessageAttachments_Size", "[FileSizeBytes] > 0");
                    table.ForeignKey(
                        name: "FK_ChatMessageAttachments_ChatConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "comm",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessageAttachments_ChatMessages_MessageId",
                        column: x => x.MessageId,
                        principalSchema: "comm",
                        principalTable: "ChatMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessageAttachments_Employees_UploadedByEmployeeId",
                        column: x => x.UploadedByEmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatMessageReactions",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MessageId = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Emoji = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatMessageReactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatMessageReactions_ChatMessages_MessageId",
                        column: x => x.MessageId,
                        principalSchema: "comm",
                        principalTable: "ChatMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessageReactions_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatMessageReadReceipts",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    MessageId = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    DeliveredAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false),
                    ReadAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatMessageReadReceipts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatMessageReadReceipts_ChatConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "comm",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessageReadReceipts_ChatMessages_MessageId",
                        column: x => x.MessageId,
                        principalSchema: "comm",
                        principalTable: "ChatMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessageReadReceipts_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChatMessageReports",
                schema: "comm",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MessageId = table.Column<long>(type: "bigint", nullable: false),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    ReportedByEmployeeId = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ReviewedByUserId = table.Column<int>(type: "int", nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    ReviewNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2(3)", precision: 3, nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatMessageReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChatMessageReports_ChatConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalSchema: "comm",
                        principalTable: "ChatConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessageReports_ChatMessages_MessageId",
                        column: x => x.MessageId,
                        principalSchema: "comm",
                        principalTable: "ChatMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChatMessageReports_Employees_ReportedByEmployeeId",
                        column: x => x.ReportedByEmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversationMembers_EmployeeId_LeftAtUtc_IsPinned",
                schema: "comm",
                table: "ChatConversationMembers",
                columns: new[] { "EmployeeId", "LeftAtUtc", "IsPinned" });

            migrationBuilder.CreateIndex(
                name: "UX_ChatConversationMembers_Active",
                schema: "comm",
                table: "ChatConversationMembers",
                columns: new[] { "ConversationId", "EmployeeId" },
                unique: true,
                filter: "[LeftAtUtc] IS NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversations_CreatedByEmployeeId",
                schema: "comm",
                table: "ChatConversations",
                column: "CreatedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversations_LastMessageAtUtc",
                schema: "comm",
                table: "ChatConversations",
                column: "LastMessageAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ChatConversations_Type_IsArchived",
                schema: "comm",
                table: "ChatConversations",
                columns: new[] { "Type", "IsArchived" });

            migrationBuilder.CreateIndex(
                name: "UX_ChatConversations_DirectKey",
                schema: "comm",
                table: "ChatConversations",
                column: "DirectKey",
                unique: true,
                filter: "[DirectKey] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ChatGroupSettings_ConversationId",
                schema: "comm",
                table: "ChatGroupSettings",
                column: "ConversationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageAttachments_ConversationId_CreatedAtUtc",
                schema: "comm",
                table: "ChatMessageAttachments",
                columns: new[] { "ConversationId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageAttachments_MessageId",
                schema: "comm",
                table: "ChatMessageAttachments",
                column: "MessageId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageAttachments_StorageKey",
                schema: "comm",
                table: "ChatMessageAttachments",
                column: "StorageKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageAttachments_UploadedByEmployeeId",
                schema: "comm",
                table: "ChatMessageAttachments",
                column: "UploadedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReactions_EmployeeId",
                schema: "comm",
                table: "ChatMessageReactions",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReactions_MessageId_EmployeeId_Emoji",
                schema: "comm",
                table: "ChatMessageReactions",
                columns: new[] { "MessageId", "EmployeeId", "Emoji" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReadReceipts_ConversationId_EmployeeId_ReadAtUtc",
                schema: "comm",
                table: "ChatMessageReadReceipts",
                columns: new[] { "ConversationId", "EmployeeId", "ReadAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReadReceipts_EmployeeId",
                schema: "comm",
                table: "ChatMessageReadReceipts",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReadReceipts_MessageId_EmployeeId",
                schema: "comm",
                table: "ChatMessageReadReceipts",
                columns: new[] { "MessageId", "EmployeeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReports_ConversationId",
                schema: "comm",
                table: "ChatMessageReports",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReports_MessageId_ReportedByEmployeeId",
                schema: "comm",
                table: "ChatMessageReports",
                columns: new[] { "MessageId", "ReportedByEmployeeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReports_ReportedByEmployeeId",
                schema: "comm",
                table: "ChatMessageReports",
                column: "ReportedByEmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessageReports_Status_CreatedAtUtc",
                schema: "comm",
                table: "ChatMessageReports",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_ConversationId_Id",
                schema: "comm",
                table: "ChatMessages",
                columns: new[] { "ConversationId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_ForwardedFromMessageId",
                schema: "comm",
                table: "ChatMessages",
                column: "ForwardedFromMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_IsFlagged_CreatedAtUtc",
                schema: "comm",
                table: "ChatMessages",
                columns: new[] { "IsFlagged", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_ReplyToMessageId",
                schema: "comm",
                table: "ChatMessages",
                column: "ReplyToMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_SenderEmployeeId_CreatedAtUtc",
                schema: "comm",
                table: "ChatMessages",
                columns: new[] { "SenderEmployeeId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatUserPresences_EmployeeId",
                schema: "comm",
                table: "ChatUserPresences",
                column: "EmployeeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationAuditLogs_ActorUserId_OccurredAtUtc",
                schema: "comm",
                table: "CommunicationAuditLogs",
                columns: new[] { "ActorUserId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationAuditLogs_OccurredAtUtc",
                schema: "comm",
                table: "CommunicationAuditLogs",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_CommunicationAuditLogs_TargetConversationId_OccurredAtUtc",
                schema: "comm",
                table: "CommunicationAuditLogs",
                columns: new[] { "TargetConversationId", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatConversationMembers",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatGroupSettings",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatMessageAttachments",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatMessageReactions",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatMessageReadReceipts",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatMessageReports",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatUserPresences",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "CommunicationAuditLogs",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatMessages",
                schema: "comm");

            migrationBuilder.DropTable(
                name: "ChatConversations",
                schema: "comm");
        }
    }
}
