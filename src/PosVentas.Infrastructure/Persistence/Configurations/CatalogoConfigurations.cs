using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PosVentas.Domain.Entities;
using PosVentas.Domain.ValueObjects;

namespace PosVentas.Infrastructure.Persistence.Configurations;

internal sealed class CategoriaConfiguration : IEntityTypeConfiguration<Categoria>
{
    public void Configure(EntityTypeBuilder<Categoria> builder)
    {
        builder.ToTable("Categorias");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.Nombre).IsRequired().HasMaxLength(Categoria.LongitudMaximaNombre);
        builder.Property(c => c.Descripcion).HasMaxLength(Categoria.LongitudMaximaDescripcion);

        builder.HasIndex(c => new { c.TenantId, c.Nombre }).IsUnique();
    }
}

internal sealed class ProductoConfiguration : IEntityTypeConfiguration<Producto>
{
    public void Configure(EntityTypeBuilder<Producto> builder)
    {
        builder.ToTable("Productos");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.Sku)
            .HasConversion(sku => sku.Value, valor => Sku.Crear(valor))
            .IsRequired()
            .HasMaxLength(Sku.LongitudMaxima);

        builder.Property(p => p.Nombre).IsRequired().HasMaxLength(Producto.LongitudMaximaNombre);
        builder.Property(p => p.CodigoBarras).HasMaxLength(Producto.LongitudMaximaCodigoBarras);
        builder.Property(p => p.Icono).HasMaxLength(Producto.LongitudMaximaIcono); // nvarchar: emojis
        // Grilla de acceso rápido del mostrador: favoritos activos del comercio
        builder.HasIndex(p => new { p.TenantId, p.EsFavorito });

        builder.ComplexProperty(p => p.PrecioCompra, money =>
        {
            money.Property(m => m.Monto).HasColumnName("PrecioCompra").HasPrecision(18, 2);
            money.Property(m => m.Moneda).HasColumnName("PrecioCompraMoneda").HasMaxLength(3).IsFixedLength();
        });

        builder.ComplexProperty(p => p.PrecioVenta, money =>
        {
            money.Property(m => m.Monto).HasColumnName("PrecioVenta").HasPrecision(18, 2);
            money.Property(m => m.Moneda).HasColumnName("PrecioVentaMoneda").HasMaxLength(3).IsFixedLength();
        });

        builder.Property(p => p.PorcentajeGanancia).HasPrecision(9, 2);
        builder.Property(p => p.PorcentajeIva).HasPrecision(5, 2);
        builder.Property(p => p.StockActual).HasPrecision(18, 3);
        builder.Property(p => p.StockMinimo).HasPrecision(18, 3);
        builder.Ignore(p => p.TieneStockBajo);
        builder.Property(p => p.RowVersion).IsRowVersion();

        builder.HasOne(p => p.Categoria)
            .WithMany()
            .HasForeignKey(p => p.CategoriaId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(p => p.Proveedor)
            .WithMany()
            .HasForeignKey(p => p.ProveedorId)
            .OnDelete(DeleteBehavior.Restrict);

        // SKU único por comercio (dos comercios pueden usar el mismo código)
        builder.HasIndex(p => new { p.TenantId, p.Sku }).IsUnique();

        // Código de barras único por comercio (lo leen los scanners del mostrador)
        builder.HasIndex(p => new { p.TenantId, p.CodigoBarras }).IsUnique().HasFilter("[CodigoBarras] IS NOT NULL");
        builder.HasIndex(p => new { p.TenantId, p.Nombre });
    }
}

internal sealed class ClienteConfiguration : IEntityTypeConfiguration<Cliente>
{
    public void Configure(EntityTypeBuilder<Cliente> builder)
    {
        builder.ToTable("Clientes");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.RazonSocial).IsRequired().HasMaxLength(Cliente.LongitudMaximaRazonSocial);
        builder.Property(c => c.Documento).HasMaxLength(Cliente.LongitudMaximaDocumento);
        builder.Property(c => c.CondicionIva).HasConversion<string>().HasMaxLength(30);
        builder.Property(c => c.Telefono).HasMaxLength(30);
        builder.Property(c => c.Email).HasMaxLength(150);
        builder.Property(c => c.Direccion).HasMaxLength(200);
        builder.Property(c => c.LimiteCredito).HasPrecision(18, 2);
        builder.Property(c => c.SaldoActual).HasPrecision(18, 2);
        builder.Property(c => c.RowVersion).IsRowVersion();
        builder.Ignore(c => c.CreditoDisponible);

        builder.HasIndex(c => new { c.TenantId, c.Documento })
            .IsUnique()
            .HasFilter("[Documento] IS NOT NULL");

        builder.HasOne<ListaPrecios>()
            .WithMany()
            .HasForeignKey(c => c.ListaPreciosId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ListaPreciosConfiguration : IEntityTypeConfiguration<ListaPrecios>
{
    public void Configure(EntityTypeBuilder<ListaPrecios> builder)
    {
        builder.ToTable("ListasPrecios");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();

        builder.Property(l => l.Nombre).IsRequired().HasMaxLength(ListaPrecios.LongitudMaximaNombre);
        builder.Property(l => l.PorcentajeGanancia).HasPrecision(7, 2);

        // Nombre único dentro de cada comercio
        builder.HasIndex(l => new { l.TenantId, l.Nombre }).IsUnique();

        // Alcance: viene siempre con la lista (el precio de cada artículo depende de él)
        builder.OwnsMany(l => l.Alcance, a =>
        {
            a.ToTable("ListasPreciosAlcance");
            a.WithOwner().HasForeignKey("ListaPreciosId");
            a.Property(x => x.Tipo).HasConversion<int>();
            a.HasKey("ListaPreciosId", nameof(AlcanceListaPrecios.Tipo), nameof(AlcanceListaPrecios.ReferenciaId));
        });
        builder.Navigation(l => l.Alcance).HasField("_alcance").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
