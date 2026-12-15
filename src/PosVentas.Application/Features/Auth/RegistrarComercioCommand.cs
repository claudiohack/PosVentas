using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Common.Suscripciones;
using PosVentas.Application.Features.Suscripciones;
using PosVentas.Domain.Common;
using PosVentas.Domain.Entities;

namespace PosVentas.Application.Features.Auth;

/// <summary>
/// Alta (onboarding) de un comercio nuevo con su usuario administrador, con una invitación de un solo uso
/// emitida por HS Tech. Crea además los datos mínimos del tenant: cliente Consumidor Final,
/// categoría General y Caja Principal. La invitación se consume en la misma transacción.
/// </summary>
public sealed record RegistrarComercioCommand(
    string TokenInvitacion,
    string NombreComercio,
    string Slug,
    string? Cuit,
    string NombreAdministrador,
    string Username,
    string Password) : IRequest<AuthResponse>;

public sealed class RegistrarComercioCommandValidator : AbstractValidator<RegistrarComercioCommand>
{
    public RegistrarComercioCommandValidator()
    {
        RuleFor(x => x.TokenInvitacion).NotEmpty().MaximumLength(200)
            .WithMessage("Falta el token de la invitación.");
        RuleFor(x => x.NombreComercio).NotEmpty().MaximumLength(Comercio.LongitudMaximaNombre);
        RuleFor(x => x.Slug).NotEmpty()
            .Matches(AuthValidationRules.PatronSlug)
            .WithMessage("El identificador debe tener 3 a 50 caracteres: minúsculas, números y guiones.");
        RuleFor(x => x.Cuit).Matches(@"^\d{2}-?\d{8}-?\d$").When(x => !string.IsNullOrWhiteSpace(x.Cuit))
            .WithMessage("El CUIT debe tener 11 dígitos (con o sin guiones).");
        RuleFor(x => x.NombreAdministrador).NotEmpty().MaximumLength(Usuario.LongitudMaximaNombre);
        RuleFor(x => x.Username).NotEmpty().Matches(AuthValidationRules.PatronUsername)
            .WithMessage("El usuario debe tener 3 a 50 caracteres: letras, números, punto, guion o guion bajo.");
        RuleFor(x => x.Password).PasswordSegura();
    }
}

public sealed class RegistrarComercioCommandHandler(
    IApplicationDbContext db,
    ICurrentTenantService tenant,
    IPasswordHasher passwordHasher,
    IJwtTokenGenerator tokenGenerator,
    IReloj reloj,
    IOptions<PruebaOptions> prueba) : IRequestHandler<RegistrarComercioCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(RegistrarComercioCommand request, CancellationToken cancellationToken)
    {
        // La invitación se busca por el hash del token. Inexistente, usada, revocada o vencida: el mismo error
        // (no se revela cuál), y se valida antes que el slug para no permitir sondear slugs sin invitación.
        var hash = TokensInvitacion.Hash(request.TokenInvitacion);
        var invitacion = await db.InvitacionesComercio.SingleOrDefaultAsync(i => i.TokenHash == hash, cancellationToken);
        if (invitacion is null || !invitacion.EstaVigente)
            throw new InvitacionInvalidaException();

        var alta = await AltaComercio.CrearAsync(db, tenant, reloj, new AltaComercio.Datos(
            request.NombreComercio, request.Slug, request.Cuit, request.NombreAdministrador, request.Username,
            passwordHasher.Hash(request.Password), Email: null), prueba.Value.FinMinimoUtc, cancellationToken);
        invitacion.Consumir(alta.Comercio.Id);

        // Una sola transacción: comercio, datos iniciales y la invitación consumida. Su RowVersion hace que
        // dos altas simultáneas con el mismo token no puedan confirmarse ambas (la segunda recibe 409).
        await db.SaveChangesAsync(cancellationToken);

        return await AltaComercio.RespuestaAsync(db, tokenGenerator, reloj, alta, cancellationToken);
    }
}

/// <summary>
/// Creación de un comercio nuevo con todo lo que necesita para arrancar, común a la invitación y al registro abierto:
/// prueba gratuita con el plan predeterminado, roles de sistema, su Administrador, Consumidor Final genérico,
/// categoría General y Caja Principal. Agrega todo al contexto; el que llama hace el SaveChanges (una transacción).
/// </summary>
internal static class AltaComercio
{
    public sealed record Datos(string NombreComercio, string Slug, string? Cuit, string NombreAdministrador, string Username,
        string PasswordHash, string? Email);

    public sealed record Resultado(Comercio Comercio, Usuario Administrador, Rol RolAdministrador, Suscripcion Suscripcion);

    /// <param name="finMinimoPruebaUtc">La prueba no termina antes de este instante (sección "Prueba"); null: solo los días fijos.</param>
    public static async Task<Resultado> CrearAsync(IApplicationDbContext db, ICurrentTenantService tenant, IReloj reloj, Datos d,
        DateTime? finMinimoPruebaUtc, CancellationToken ct)
    {
        var slug = Comercio.NormalizarSlug(d.Slug);
        if (await db.Comercios.AnyAsync(c => c.Slug == slug, ct))
            throw new ConflictException($"El identificador de comercio '{slug}' ya está en uso.");

        var comercio = Comercio.Crear(d.NombreComercio, slug, d.Cuit);
        db.Comercios.Add(comercio);

        // Prueba gratuita con el plan predeterminado (lo define HS Tech en la administración de planes).
        var plan = await db.Planes.Include(p => p.Modulos).SingleOrDefaultAsync(p => p.EsPredeterminado, ct)
            ?? throw new DomainException("No hay un plan predeterminado para la prueba gratuita. Avisale a HS Tech.");
        var suscripcion = Suscripcion.IniciarPrueba(comercio.Id, plan, reloj.AhoraUtc, finMinimoPruebaUtc);
        db.Suscripciones.Add(suscripcion);

        // A partir de acá todo lo que se cree queda asignado a este comercio.
        tenant.EstablecerTenant(comercio.Id);

        // Roles de sistema (Administrador, Supervisor, Cajero); el que da de alta el comercio es su Administrador.
        var roles = Rol.CrearRolesDeSistema();
        db.Roles.AddRange(roles);
        var rolAdministrador = roles.Single(r => r.EsAdministrador);

        var admin = Usuario.Crear(d.NombreAdministrador, d.Username, d.PasswordHash, rolAdministrador, d.Email);
        db.Usuarios.Add(admin);
        db.Clientes.Add(Cliente.CrearConsumidorFinalGenerico());
        db.Categorias.Add(Categoria.Crear("General", "Categoría por defecto", 0));
        db.Proveedores.Add(Proveedor.CrearGenerico());
        db.Cajas.Add(Caja.Crear("Caja Principal"));
        admin.RegistrarLogin();

        return new Resultado(comercio, admin, rolAdministrador, suscripcion);
    }

    /// <summary>JWT del Administrador recién creado (entra directo a la app).</summary>
    public static async Task<AuthResponse> RespuestaAsync(IApplicationDbContext db, IJwtTokenGenerator tokenGenerator, IReloj reloj,
        Resultado alta, CancellationToken ct)
    {
        var token = tokenGenerator.Generar(alta.Administrador, alta.RolAdministrador);
        var vigente = await SuscripcionActual.ConsultarAsync(db, alta.Comercio.Id, reloj.AhoraUtc, ct);
        return AuthResponse.Crear(token, alta.Administrador, alta.RolAdministrador, alta.Comercio, esAdministradorPlataforma: false, vigente);
    }
}
