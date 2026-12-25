using System;
using System.Collections.Generic;

namespace AO.Server.Entities;

public class FamilyEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = "Mi familia";
    public int AdminTutorId { get; set; }
    public UserAccountEntity? AdminTutor { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<UserAccountEntity> Members { get; set; } = new List<UserAccountEntity>();
    public ICollection<Workstation> Workstations { get; set; } = new List<Workstation>();
}
