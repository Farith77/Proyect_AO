using System;

namespace AO.Server.Entities;

public class FamilyInviteEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public int FamilyId { get; set; }
    public FamilyEntity? Family { get; set; }
    public int CreatedByUserId { get; set; }
    public string Status { get; set; } = "pending"; // pending, used, expired
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddMinutes(15);
    public int? UsedByUserId { get; set; }
    public DateTime? UsedAtUtc { get; set; }
}
