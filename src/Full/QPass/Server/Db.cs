using Microsoft.EntityFrameworkCore;

namespace QPass.Server;

// Сущности - таблицы
// Пользователь
public class User
{
    public int Id { get; set; }
    public int? DepartmentId { get; set; }
    public string FullName { get; set; } = "";
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "";
    public string Category { get; set; } = "";
    public string? StudyGroup { get; set; }
    public int Reputation { get; set; }
    public bool IsActive { get; set; }
}

// Подразделение
public class Department
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Location { get; set; }
    public bool IsActive { get; set; }
}

// Услуга подразделения
public class Service
{
    public int Id { get; set; }
    public int DepartmentId { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string QueueMode { get; set; } = "";
    public int? SlotMinutes { get; set; }
    public int DefaultCapacity { get; set; } = 1;
    public int LiveWaitMinutes { get; set; } = 10;
    public bool IsMandatory { get; set; }
    public bool IsIssuingPaused { get; set; }
    public bool IsActive { get; set; }
}

// Слот
public class TimeSlot
{
    public int Id { get; set; }
    public int ServiceId { get; set; }
    public int? StaffUserId { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public int Capacity { get; set; }
    public string? Location { get; set; }
    public string? Title { get; set; }
    public bool IsCancelled { get; set; }
}

// Слот для чтения
public class SlotAvailability
{
    public int TimeSlotId { get; set; }
    public int ServiceId { get; set; }
    public int? StaffUserId { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public int Capacity { get; set; }
    public string? Location { get; set; }
    public string? Title { get; set; }
    public bool IsCancelled { get; set; }
    public int FreePlaces { get; set; }
}

// Талон
public class Ticket
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int DepartmentId { get; set; }
    public int ServiceId { get; set; }
    public int? TimeSlotId { get; set; }
    public string Number { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Status { get; set; } = "";
    public bool IsGroup { get; set; }
    public bool IsUrgent { get; set; }
    public DateTime QueueDate { get; set; }
    public string? GroupName { get; set; }
    public int? AffectedCount { get; set; }
    public string? Topic { get; set; }
    public string? UrgentReason { get; set; }
    public string? ReviewState { get; set; }
    public string? StaffComment { get; set; }
    public string? CancelReason { get; set; }
    public DateTime CreatedAt { get; set; }
}

// Привязка Telegram
public class TelegramLink
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public long? TelegramId { get; set; }
    public string? LinkCode { get; set; }
    public DateTime? CodeExpiresAt { get; set; }
    public DateTime? LinkedAt { get; set; }
}

// История изменений репутации
public class ReputationChange
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int Delta { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

// Ограничение на запись
public class UserRestriction
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Type { get; set; } = "Manual";
    public int? CreatedByUserId { get; set; }
    public int? RevokedByUserId { get; set; }
    public string? RevokeReason { get; set; }
    public string Reason { get; set; } = "";
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

// Обращение в техподдержку
public class SupportRequest
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public bool EscalatedToAdmin { get; set; }
    public string Category { get; set; } = "";
    public string Description { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Response { get; set; }
    public int? AssignedToUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}

// Назначение
public class StaffAssignment
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int DepartmentId { get; set; }
    public int? ServiceId { get; set; }
}

// Уведомление пользователю
public class Notification
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int? TicketId { get; set; }
    public string Type { get; set; } = "";
    public string Channel { get; set; } = "";
    public string? Message { get; set; }
    public DateTime SendAt { get; set; }
    public string Status { get; set; } = "";
    public bool IsRead { get; set; }
}

// Журнал действий
public class AuditLog
{
    public long Id { get; set; }
    public int? ActorUserId { get; set; }
    public string Action { get; set; } = "";
    public string EntityName { get; set; } = "";
    public int? EntityId { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}

// Статистика по услугам
public class ServiceStat
{
    public int ServiceId { get; set; }
    public string Department { get; set; } = "";
    public string Service { get; set; } = "";
    public int TotalTickets { get; set; }
    public int Completed { get; set; }
    public int CancelledByUser { get; set; }
    public int CancelledByDept { get; set; }
    public int NoShow { get; set; }
}

// Результат процедур
public class TicketResultRow
{
    public int TicketId { get; set; }
}

// Контекст БД - чтение и запись в бд
public class QueueDb : DbContext
{
    public QueueDb(DbContextOptions<QueueDb> options) : base(options) { }
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<TimeSlot> TimeSlots => Set<TimeSlot>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TelegramLink> TelegramLinks => Set<TelegramLink>();
    public DbSet<ReputationChange> ReputationChanges => Set<ReputationChange>();
    public DbSet<UserRestriction> UserRestrictions => Set<UserRestriction>();
    public DbSet<SupportRequest> SupportRequests => Set<SupportRequest>();
    public DbSet<SlotAvailability> SlotViews => Set<SlotAvailability>();
    public DbSet<StaffAssignment> StaffAssignments => Set<StaffAssignment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ServiceStat> ServiceStats => Set<ServiceStat>();

    // Особые настройки модели
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<SlotAvailability>().HasNoKey().ToView("vw_SlotAvailability");
        b.Entity<ServiceStat>().HasNoKey().ToView("vw_ServiceStats");
    }
}
