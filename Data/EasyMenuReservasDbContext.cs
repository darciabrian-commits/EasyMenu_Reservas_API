using EasyMenu.Reservas.API.Models;
using Microsoft.EntityFrameworkCore;

namespace EasyMenu.Reservas.API.Data
{
    public class EasyMenuReservasDbContext : DbContext
    {
        public EasyMenuReservasDbContext(
            DbContextOptions<EasyMenuReservasDbContext> options)
            : base(options)
        {
        }

        public DbSet<Mesa> Mesas { get; set; }

        public DbSet<Reserva> Reservas { get; set; }

        public DbSet<IdempotenciaReserva> IdempotenciasReserva { get; set; }

        public DbSet<ConfiguracionRestaurante> ConfiguracionRestaurante { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Mesa>()
                .HasIndex(m => m.Numero)
                .IsUnique();

            modelBuilder.Entity<Reserva>()
                .HasOne(r => r.Mesa)
                .WithMany(m => m.Reservas)
                .HasForeignKey(r => r.MesaId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Reserva>()
                .Property(r => r.Estado)
                .HasMaxLength(20);

            modelBuilder.Entity<Reserva>()
                .Property(r => r.CodigoConsultaHash)
                .HasMaxLength(64)
                .IsUnicode(false);

            modelBuilder.Entity<Reserva>()
                .Property(r => r.DuracionMinutos)
                .HasDefaultValue(90);

            modelBuilder.Entity<Reserva>()
                .HasIndex(r => r.CodigoConsultaHash)
                .IsUnique()
                .HasFilter("[CodigoConsultaHash] IS NOT NULL");

            modelBuilder.Entity<Reserva>()
                .HasIndex(r => new
                {
                    r.MesaId,
                    r.FechaReserva,
                    r.HoraReserva
                })
                .IsUnique()
                .HasFilter("[Estado] <> N'CANCELADA'");

            modelBuilder.Entity<IdempotenciaReserva>(entity =>
            {
                entity.HasKey(i => i.ClaveHash);
                entity.Property(i => i.ClaveHash)
                    .HasMaxLength(64)
                    .IsUnicode(false);
                entity.Property(i => i.SolicitudHash)
                    .HasMaxLength(64)
                    .IsUnicode(false)
                    .IsRequired();
                entity.HasOne(i => i.Reserva)
                    .WithMany()
                    .HasForeignKey(i => i.ReservaId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<ConfiguracionRestaurante>(entity =>
            {
                entity.HasKey(configuration => configuration.Id);
                entity.Property(configuration => configuration.HorariosSemanalesJson)
                    .IsRequired();
                entity.Property(configuration => configuration.HorariosEspecialesJson)
                    .IsRequired();
                entity.Property(configuration => configuration.ZonaHorariaId)
                    .HasMaxLength(64)
                    .IsRequired();
                entity.Property(configuration => configuration.Version)
                    .IsRowVersion();
            });
        }
    }
}