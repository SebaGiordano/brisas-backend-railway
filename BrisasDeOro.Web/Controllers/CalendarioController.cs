using System.Text.Json;
using BrisasDeOro.Web.Data;
using BrisasDeOro.Web.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BrisasDeOro.Web.Controllers;

[Authorize(Roles = "Administrador,Viewer")]
public class CalendarioController : Controller
{
    private readonly ApplicationDbContext _context;

    public CalendarioController(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IActionResult> Index()
    {
        // Rango dinámico: en vez de una ventana fija (que se corre sola con el paso
        // del tiempo y termina excluyendo reservas viejas reales), se calcula a partir
        // de las fechas mínima/máxima que existan realmente en la base — igual criterio
        // que ya usa el JS del Calendario para dibujar el rango de columnas.
        var hoy = DateTime.Today;
        var pisoMinimo   = hoy.AddMonths(-7);
        var pisoMaximo   = hoy.AddMonths(7);

        var extremos = await _context.Reservas
            .Where(r => r.Estado != EstadoReserva.Cancelada)
            .Select(r => new { r.FechaIngreso, r.FechaSalida })
            .ToListAsync();

        var desde = extremos.Any()
            ? new[] { pisoMinimo, extremos.Min(r => r.FechaIngreso) }.Min()
            : pisoMinimo;
        var hasta = extremos.Any()
            ? new[] { pisoMaximo, extremos.Max(r => r.FechaSalida) }.Max()
            : pisoMaximo;

        var reservas = await _context.Reservas
            .Where(r => r.Estado != EstadoReserva.Cancelada
                     && r.FechaIngreso < hasta
                     && r.FechaSalida  > desde)
            .Include(r => r.Pagos)
            .Include(r => r.Alojamiento)
            .Include(r => r.UnidadesGrupales)
                .ThenInclude(u => u.Alojamiento)
            .Include(r => r.GrupoVinculado)
            .ToListAsync();

        var alojamientos = await _context.Alojamientos
            .Select(a => new { a.Id, a.Nombre, a.Capacidad })
            .ToListAsync();

        var reservaIds = reservas.Select(r => r.Id).ToList();

        var diasAirePorReserva = await _context.ReservaAireDias
            .Where(a => reservaIds.Contains(a.ReservaId))
            .GroupBy(a => a.ReservaId)
            .Select(g => new { reservaId = g.Key, cantidad = g.Count() })
            .ToDictionaryAsync(x => x.reservaId, x => x.cantidad);

        var desayunoPorReserva = await _context.ReservaDesayunoDias
            .Where(d => reservaIds.Contains(d.ReservaId))
            .GroupBy(d => d.ReservaId)
            .Select(g => new { reservaId = g.Key, dias = g.Count(), monto = g.Sum(x => x.MontoDia) })
            .ToDictionaryAsync(x => x.reservaId, x => new { x.dias, x.monto });

        var reservasData = reservas.Select(r =>
        {
            var totalCobrado   = r.Pagos.Sum(p => p.Monto);
            var saldoPendiente = r.MontoTotal - totalCobrado;

            var noches = (r.FechaSalida - r.FechaIngreso).Days;
            var cantAireDias    = diasAirePorReserva.TryGetValue(r.Id, out var ad) ? ad : 0;
            var subtotalAire    = r.PrecioAireDiario.HasValue ? cantAireDias * r.PrecioAireDiario.Value : 0;
            var diasDesayuno    = r.DesayunoParcial && desayunoPorReserva.TryGetValue(r.Id, out var dd) ? dd.dias : 0;
            var subtotalDesayuno = r.DesayunoParcial && desayunoPorReserva.TryGetValue(r.Id, out var dd2) ? dd2.monto : 0;

            return new
            {
                id                = r.Id,
                alojamientoId     = r.AlojamientoId,
                nombreAlojamiento = r.Alojamiento.Nombre,
                nombreHuesped     = r.NombreHuesped,
                cantidadHuespedes = r.CantidadHuespedes,
                incluyeDesayuno   = r.IncluyeDesayuno,
                desayunoParcial   = r.DesayunoParcial,
                diasDesayuno,
                mananasPosibles   = noches,
                subtotalAire,
                subtotalDesayuno,
                fechaIngreso      = r.FechaIngreso.ToString("yyyy-MM-dd"),
                fechaSalida       = r.FechaSalida.ToString("yyyy-MM-dd"),
                montoTotal        = r.MontoTotal,
                precioPorDia      = noches > 0 && !r.EsInvitacion
                                        ? Math.Round((r.MontoTotal - subtotalAire - subtotalDesayuno) / noches, 0)
                                        : (decimal?)null,
                esInvitacion      = r.EsInvitacion,
                esGrupal          = r.EsGrupal,
                grupoVinculadoId  = r.GrupoVinculadoId,
                etiquetaGrupoVinculado = r.GrupoVinculado?.Etiqueta,
                unidadesGrupales  = r.EsGrupal
                    ? r.UnidadesGrupales.Select(u => new
                      {
                          alojamientoId = u.AlojamientoId,
                          nombre        = u.Alojamiento.Nombre,
                          personas      = u.CantidadHuespedes,
                          tipo          = u.Alojamiento.Tipo.ToString()
                      }).ToList()
                    : null,
                totalCobrado,
                saldoPendiente
            };
        }).ToList();

        var apartDetalles = await _context.ApartDetalles.ToListAsync();
        var apartMapData  = apartDetalles.Select(d => new
        {
            apartId = d.AlojamientoApartId,
            hab1Id  = d.AlojamientoHab1Id,
            hab2Id  = d.AlojamientoHab2Id
        });

        var opts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        ViewBag.ReservasJson     = JsonSerializer.Serialize(reservasData, opts);
        ViewBag.AlojamientosJson = JsonSerializer.Serialize(alojamientos, opts);
        ViewBag.ApartMapJson     = JsonSerializer.Serialize(apartMapData,  opts);
        ViewBag.EsAdmin          = User.IsInRole("Administrador");

        return View();
    }
}
