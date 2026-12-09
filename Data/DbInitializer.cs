using dugunsalonu.Models;
using dugunsalonu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using System;
using System.Collections.Generic;
using System.Linq;

namespace dugunsalonu.Data
{
    public static class DbInitializer
    {
        /// <summary>
        /// Veritabanını EF Migrations ile günceller.
        ///
        /// Önceki sürümler EnsureCreated() kullanıyordu: bu yöntemle oluşturulan veritabanlarında
        /// __EFMigrationsHistory tablosu yoktur ve Migrate() mevcut tabloları yeniden oluşturmaya çalışıp hata verir.
        /// Bu durumda mevcut şemaya bakılarak eski migration'lar "uygulanmış" olarak işaretlenir (baseline),
        /// ardından yalnızca yeni migration'lar uygulanır.
        /// </summary>
        public static void Initialize(ApplicationDbContext context, bool seedDemoData, ILogger logger)
        {
            BaselineLegacyDatabase(context, logger);
            context.Database.Migrate();

            if (seedDemoData)
            {
                SeedDemoEvent(context);
            }
        }

        // EnsureCreated ile oluşturulmuş veritabanlarını tespit etmek için: migration → şemada var olduğunu gösteren kontrol
        private static readonly (string Migration, string Check)[] LegacyMigrations =
        {
            ("20260212083153_InitialCreate", "OBJECT_ID(N'[WeddingEvents]') IS NOT NULL"),
            ("20260212113239_AddIdentitySchema", "OBJECT_ID(N'[AspNetUsers]') IS NOT NULL"),
            ("20260212115519_AddUserIdToWeddingEvents", "COL_LENGTH(N'WeddingEvents', N'UserId') IS NOT NULL"),
            ("20260212140311_AddPlanTypeToWeddingEvents", "COL_LENGTH(N'WeddingEvents', N'PlanType') IS NOT NULL"),
            ("20260213112652_AddSalonDetails", "COL_LENGTH(N'WeddingEvents', N'SalonName') IS NOT NULL"),
            ("20260507090245_AddGuestSessionId", "COL_LENGTH(N'GuestEntries', N'GuestSessionId') IS NOT NULL"),
        };

        private static void BaselineLegacyDatabase(ApplicationDbContext context, ILogger logger)
        {
            if (!context.Database.IsSqlServer() || !context.Database.CanConnect())
                return;

            bool historyExists = ScalarBool(context, "SELECT CASE WHEN OBJECT_ID(N'[__EFMigrationsHistory]') IS NOT NULL THEN 1 ELSE 0 END");
            bool tablesExist = ScalarBool(context, "SELECT CASE WHEN OBJECT_ID(N'[WeddingEvents]') IS NOT NULL THEN 1 ELSE 0 END");

            if (!tablesExist) return; // Boş veritabanı: Migrate() her şeyi oluşturur.

            if (historyExists)
            {
                bool hasRows = ScalarBool(context, "SELECT CASE WHEN EXISTS (SELECT 1 FROM [__EFMigrationsHistory]) THEN 1 ELSE 0 END");
                if (hasRows) return; // Normal durum
            }

            logger.LogWarning("Migration geçmişi olmayan (EnsureCreated ile oluşturulmuş) veritabanı bulundu; mevcut şema baseline olarak işaretleniyor.");

            if (!historyExists)
            {
                context.Database.ExecuteSqlRaw(@"CREATE TABLE [__EFMigrationsHistory] (
                    [MigrationId] nvarchar(150) NOT NULL,
                    [ProductVersion] nvarchar(32) NOT NULL,
                    CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId]));");
            }

            foreach (var (migration, check) in LegacyMigrations)
            {
                if (!ScalarBool(context, $"SELECT CASE WHEN {check} THEN 1 ELSE 0 END"))
                    break; // Sonraki migration'lar normal şekilde uygulanacak

                context.Database.ExecuteSqlRaw(
                    "INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion]) VALUES ({0}, {1})",
                    migration, "10.0.0");
                logger.LogInformation("Baseline: {Migration} uygulanmış olarak işaretlendi.", migration);
            }
        }

        private static bool ScalarBool(ApplicationDbContext context, string sql)
        {
            var connection = context.Database.GetDbConnection();
            var shouldClose = connection.State != System.Data.ConnectionState.Open;
            if (shouldClose) connection.Open();
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                var result = command.ExecuteScalar();
                return Convert.ToInt32(result) == 1;
            }
            finally
            {
                if (shouldClose) connection.Close();
            }
        }

        /// <summary>
        /// Yalnızca geliştirme ortamı: sahibi olmayan bir demo etkinliği oluşturur (/event/ahmet-ayse).
        /// Üretimde sahipsiz etkinlik herkesin yükleme yapabileceği ama kimsenin yönetemeyeceği bir hedef olurdu.
        /// </summary>
        private static void SeedDemoEvent(ApplicationDbContext context)
        {
            if (context.WeddingEvents.Any(e => e.Slug == "ahmet-ayse"))
                return;

            context.WeddingEvents.Add(new WeddingEvent
            {
                CoupleName = "Ahmet & Ayşe",
                EventDate = AppTime.Today,
                Slug = "ahmet-ayse",
                ThemeColor = "#D4AF37",
                PlanType = PlanType.Pro,
                CreatedAt = AppTime.Now
            });
            context.SaveChanges();
        }
    }
}
