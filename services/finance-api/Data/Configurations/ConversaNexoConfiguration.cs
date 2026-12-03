using Financas.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Financas.Data.Configurations;

public sealed class ConversaNexoConfiguration : IEntityTypeConfiguration<ConversaNexo>
{
    public void Configure(EntityTypeBuilder<ConversaNexo> builder)
    {
        builder.ToTable("conversas_nexo");
        builder.HasKey(conversa => conversa.UsuarioId);
        builder.Property(conversa => conversa.UsuarioId).HasColumnType("char(36)").ValueGeneratedNever();
        builder.Property(conversa => conversa.Revisao).HasColumnType("char(36)").IsConcurrencyToken();
        builder.Property(conversa => conversa.Historico).IsRequired();
    }
}
