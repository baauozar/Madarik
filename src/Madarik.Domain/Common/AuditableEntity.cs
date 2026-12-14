namespace Madarik.Domain.Common
{
    public abstract class AuditableEntity : BaseEntity
    {
        /// <summary>Filled by AuditAndOutboxInterceptor on insert, using the injected TimeProvider time.</summary>
        public DateTime CreatedAtUtc { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? LastModifiedAtUtc { get; set; }
        public string? LastModifiedBy { get; set; }
    }
}
