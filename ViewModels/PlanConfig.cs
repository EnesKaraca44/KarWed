using System;
using dugunsalonu.Models;
using dugunsalonu.Services;

namespace dugunsalonu.ViewModels
{
    /// <summary>
    /// Plan fiyatları ve haklarının TEK kaynağı. Landing, ödeme ve panel sayfaları ile
    /// sunucu tarafı kontroller (yükleme limiti/süresi, depolama süresi, marka) buradan okur.
    /// Not: Plus planı satılmıyor; mevcut Plus kayıtları Free haklarıyla çalışır.
    /// </summary>
    public static class PlanConfig
    {
        public static readonly string[] PaidPlans = { "Pro", "SalonBusiness" };

        public static bool IsPaidPlanName(string? plan) => plan != null && Array.IndexOf(PaidPlans, plan) >= 0;

        public static bool IsPaid(PlanType planType) => planType is PlanType.Pro or PlanType.SalonBusiness;

        public static string DisplayName(PlanType planType) => planType switch
        {
            PlanType.Pro => "Pro",
            PlanType.SalonBusiness => "Salon Business",
            _ => "Ücretsiz"
        };

        public static string DisplayName(string? plan) =>
            Enum.TryParse<PlanType>(plan, true, out var p) ? DisplayName(p) : "Ücretsiz";

        public static string GetPrice(string plan) => plan switch
        {
            "Pro" => "2.000",
            "SalonBusiness" => "4.999",
            _ => "0"
        };

        public static string GetPriceRaw(string plan) => plan switch
        {
            "Pro" => "2000",
            "SalonBusiness" => "4999",
            _ => "0"
        };

        public static decimal GetPriceAmount(string plan) => plan switch
        {
            "Pro" => 2000m,
            "SalonBusiness" => 4999m,
            _ => 0m
        };

        public static string GetOldPrice(string plan) => plan switch
        {
            "Pro" => "3.999",
            "SalonBusiness" => "7.999",
            _ => ""
        };

        public static string GetUploadLimit(string plan) => plan switch
        {
            "Pro" => "Sınırsız",
            "SalonBusiness" => "Sınırsız",
            _ => "50"
        };

        public static string GetStorageDays(string plan) => plan switch
        {
            "Pro" => "365",
            "SalonBusiness" => "365",
            _ => "7"
        };

        public static string GetUploadDays(string plan) => plan switch
        {
            "Pro" => "30",
            "SalonBusiness" => "30",
            _ => "1"
        };

        /// <summary>Plan bazlı depolama süresi (gün). Albümde içerik bu süre boyunca görünür.</summary>
        public static int GetStorageDaysInt(PlanType planType) => planType switch
        {
            PlanType.Pro => 365,
            PlanType.SalonBusiness => 365,
            _ => 7 // Free, Plus
        };

        /// <summary>Plan bazlı yükleme süresi (gün). Etkinlik tarihinden itibaren bu kadar gün yükleme yapılabilir.</summary>
        public static int GetUploadDaysInt(PlanType planType) => planType switch
        {
            PlanType.Pro => 30,
            PlanType.SalonBusiness => 30,
            _ => 1
        };

        /// <summary>Plan bazlı yükleme limiti (adet, onaylı + bekleyen).</summary>
        public static int GetUploadLimitInt(PlanType planType) => planType switch
        {
            PlanType.Pro => int.MaxValue,
            PlanType.SalonBusiness => int.MaxValue,
            _ => 50
        };

        /// <summary>Salon adı/logo ile beyaz etiket (white label) yalnızca Salon Business planında.</summary>
        public static bool CanUseCustomBranding(PlanType planType) => planType == PlanType.SalonBusiness;

        /// <summary>Etkinlik tarihinden itibaren yükleme yapılabilecek son gün (dahil).</summary>
        public static DateTime GetUploadDeadline(WeddingEvent e) => e.EventDate.Date.AddDays(GetUploadDaysInt(e.PlanType));

        /// <summary>Albüm ve slayt içeriğinin görünür kalacağı son gün (dahil).</summary>
        public static DateTime GetStorageEndDate(WeddingEvent e) => e.EventDate.Date.AddDays(GetStorageDaysInt(e.PlanType));

        public static bool IsUploadPeriodExpired(WeddingEvent e) => AppTime.Today > GetUploadDeadline(e);

        public static bool IsStorageExpired(WeddingEvent e) => AppTime.Today > GetStorageEndDate(e);
    }
}
