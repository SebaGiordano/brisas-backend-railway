using System.Text.RegularExpressions;
using BrisasDeOro.Web.Data;
using BrisasDeOro.Web.Models;
using BrisasDeOro.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BrisasDeOro.Web.Controllers;

[Authorize(Roles = "Administrador,Viewer")]
public class InicioController : Controller
{
    private readonly ApplicationDbContext _context;

    public InicioController(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IActionResult> Index()
    {
        var hoy    = DateOnly.FromDateTime(DateTime.Today);
        var manana = hoy.AddDays(1);

        // Una sola consulta cubre todos los datos necesarios:
        // activas hoy, check-ins/outs hoy y mañana, pendientes 24 hs.
        var reservas = await _context.Reservas
            .Where(r => r.Estado != EstadoReserva.Cancelada
                     && r.FechaIngreso < manana.AddDays(1).ToDateTime(TimeOnly.MinValue)
                     && r.FechaSalida  >= hoy.ToDateTime(TimeOnly.MinValue))
            .Include(r => r.Alojamiento)
            .Include(r => r.Pagos)
            .Include(r => r.DesayunoDias)
            .Include(r => r.UnidadesGrupales)
                .ThenInclude(u => u.Alojamiento)
            .ToListAsync();

        var alojamientos = (await _context.Alojamientos
            .Where(a => a.Activo)
            .ToListAsync())
            .OrderBy(a => a.Tipo == TipoAlojamiento.Habitacion ? 0
                        : a.Tipo == TipoAlojamiento.Apart      ? 1 : 2)
            .ThenBy(a => NumeroEnNombre(a.Nombre))
            .ThenBy(a => a.Nombre)
            .ToList();

        // ── Apart → display con habitaciones ─────────────────────────────────
        var apartDetalles = await _context.ApartDetalles.ToListAsync();
        var alojNombreMap = alojamientos.ToDictionary(a => a.Id, a => a.Nombre);
        var apartHabsStr  = apartDetalles.ToDictionary(
            det => det.AlojamientoApartId,
            det =>
            {
                var n1 = alojNombreMap.TryGetValue(det.AlojamientoHab1Id, out var s1) ? NumeroEnNombre(s1).ToString() : "?";
                var n2 = alojNombreMap.TryGetValue(det.AlojamientoHab2Id, out var s2) ? NumeroEnNombre(s2).ToString() : "?";
                return $"Hab. {n1} / {n2}";
            });

        // ── Helpers locales ───────────────────────────────────────────────────
        DateOnly FI(Reserva r) => DateOnly.FromDateTime(r.FechaIngreso);
        DateOnly FS(Reserva r) => DateOnly.FromDateTime(r.FechaSalida);

        string NombreAloj(Alojamiento a) =>
            a.Tipo == TipoAlojamiento.Apart && apartHabsStr.TryGetValue(a.Id, out var habs)
                ? $"{a.Nombre} ({habs})"
                : a.Nombre;

        // Una reserva grupal "posee" todas las unidades de UnidadesGrupales, no solo
        // la representativa (AlojamientoId). Esta es la fuente de verdad para saber
        // si un alojamiento está vinculado a una reserva determinada.
        bool PerteneceAReserva(Reserva r, int alojamientoId) =>
            r.EsGrupal && r.UnidadesGrupales.Count > 0
                ? r.UnidadesGrupales.Any(u => u.AlojamientoId == alojamientoId)
                : r.AlojamientoId == alojamientoId;

        // ── Check-ins / outs ──────────────────────────────────────────────────
        // Reserva grupal: se listan todas las unidades del grupo (ReservaAlojamientos),
        // no solo la unidad representativa.
        MovimientoItem CrearMovimiento(Reserva r) =>
            r.EsGrupal && r.UnidadesGrupales.Count > 0
                ? new MovimientoItem
                  {
                      ReservaId = r.Id,
                      NombreHuesped = r.NombreHuesped,
                      EsGrupal = true,
                      NombresUnidadesGrupales = r.UnidadesGrupales
                          .Select(u => NombreAloj(u.Alojamiento))
                          .ToList()
                  }
                : new MovimientoItem
                  {
                      ReservaId = r.Id, NombreHuesped = r.NombreHuesped,
                      NombreAlojamiento = NombreAloj(r.Alojamiento)
                  };

        var checkInsHoy      = reservas.Where(r => FI(r) == hoy).Select(CrearMovimiento).ToList();
        var checkOutsHoy     = reservas.Where(r => FS(r) == hoy).Select(CrearMovimiento).ToList();
        var checkInsManana   = reservas.Where(r => FI(r) == manana).Select(CrearMovimiento).ToList();
        var checkOutsManana  = reservas.Where(r => FS(r) == manana).Select(CrearMovimiento).ToList();

        // ── Activas hoy (FI <= hoy < FS) ─────────────────────────────────────
        var activasHoy = reservas.Where(r => FI(r) <= hoy && FS(r) > hoy).ToList();

        // ── Plazas ocupadas hoy (sin invitaciones) ────────────────────────────
        var plazas = activasHoy.Where(r => !r.EsInvitacion).Sum(r => r.CantidadHuespedes);

        // Plazas de estadías de invitación activas hoy (no se suman al total comercial; se informan aparte)
        var plazasInvitacion = activasHoy.Where(r => r.EsInvitacion).Sum(r => r.CantidadHuespedes);

        // ── Desayuno parcial: mañanas tildadas por (reserva, unidad) ──────────
        var desayunoDiasRaw = reservas
            .Where(r => r.DesayunoParcial)
            .SelectMany(r => r.DesayunoDias.Select(d =>
                (ReservaId: r.Id, d.AlojamientoId, Dia: DateOnly.FromDateTime(d.Fecha))))
            .ToList();

        var diasDesayuno = desayunoDiasRaw.ToHashSet();

        var mananasPorUnidad = desayunoDiasRaw
            .GroupBy(x => (x.ReservaId, x.AlojamientoId))
            .ToDictionary(g => g.Key, g => g.Select(x => x.Dia).OrderBy(d => d).ToList());

        // Una unidad desayuna ese día si la reserva incluye desayuno, el día cae dentro
        // de la estadía (FI < dia <= FS) y, si es "parcial", esa mañana fue tildada para
        // esa unidad puntual. Sin "parcial", todas las mañanas de la estadía cuentan,
        // igual que siempre.
        bool Desayuna(Reserva r, int alojamientoId, DateOnly dia) =>
            r.IncluyeDesayuno && FI(r) < dia && FS(r) >= dia &&
            (!r.DesayunoParcial || diasDesayuno.Contains((r.Id, alojamientoId, dia)));

        (bool primero, bool ultimo) CalcularPrimeroUltimo(Reserva r, int alojamientoId, DateOnly dia)
        {
            if (!r.DesayunoParcial)
            {
                var p = dia == FI(r).AddDays(1);
                var u = dia == FS(r) && !p;
                return (p, u);
            }
            if (!mananasPorUnidad.TryGetValue((r.Id, alojamientoId), out var mananas) || mananas.Count == 0)
                return (false, false);
            var primeroParcial = dia == mananas[0];
            var ultimoParcial  = dia == mananas[^1] && !primeroParcial;
            return (primeroParcial, ultimoParcial);
        }

        // Suma de comensales de un día dado, unidad por unidad (una reserva grupal
        // puede tener unidades que desayunan y otras que no, aunque en esta etapa
        // ninguna grupal puede ser "parcial").
        int ComensalesDia(DateOnly dia, bool soloInvitacion)
        {
            var total = 0;
            foreach (var r in reservas)
            {
                if (soloInvitacion && !r.EsInvitacion) continue;
                if (!r.IncluyeDesayuno) continue;

                if (r.EsGrupal && r.UnidadesGrupales.Count > 0)
                {
                    foreach (var u in r.UnidadesGrupales)
                        if (Desayuna(r, u.AlojamientoId, dia)) total += u.CantidadHuespedes;
                }
                else if (Desayuna(r, r.AlojamientoId, dia))
                {
                    total += r.CantidadHuespedes;
                }
            }
            return total;
        }

        // ── Comensales desayuno hoy / mañana ──────────────────────────────────
        // FI < día: excluye quien ingresa ese día (no desayuna el día de llegada)
        // FS >= día: incluye quien hace checkout ese día (desayuna antes de irse)
        var comensalesHoy    = ComensalesDia(hoy, soloInvitacion: false);
        var comensales       = ComensalesDia(manana, soloInvitacion: false);
        var comensalesInvHoy = ComensalesDia(hoy, soloInvitacion: true);
        var comensalesInvManana = ComensalesDia(manana, soloInvitacion: true);

        // ── Detalle de desayunos por unidad ──────────────────────────────────
        // Mismo orden que el Calendario: habitaciones, aparts, cabañas, casa.
        int TierUnidad(Alojamiento a) =>
            a.Tipo == TipoAlojamiento.Habitacion ? 0
          : a.Tipo == TipoAlojamiento.Apart      ? 1
          : a.Tipo == TipoAlojamiento.Cabaña     ? 2
          : 3;

        List<DesayunoItem> ConstruirDesayuno(DateOnly dia)
        {
            var items = new List<DesayunoItem>();

            foreach (var r in reservas.Where(r => r.IncluyeDesayuno && FI(r) < dia && FS(r) >= dia))
            {
                if (r.EsGrupal && r.UnidadesGrupales.Count > 0)
                {
                    foreach (var u in r.UnidadesGrupales)
                    {
                        if (!Desayuna(r, u.AlojamientoId, dia)) continue;
                        var (primero, ultimo) = CalcularPrimeroUltimo(r, u.AlojamientoId, dia);

                        items.Add(new DesayunoItem
                        {
                            ReservaId     = r.Id,
                            NombreHuesped = r.NombreHuesped,
                            Unidad        = NombreAloj(u.Alojamiento),
                            Personas      = u.CantidadHuespedes,
                            Primero       = primero,
                            Ultimo        = ultimo,
                            Orden         = TierUnidad(u.Alojamiento)
                        });
                    }
                }
                else if (Desayuna(r, r.AlojamientoId, dia))
                {
                    var (primero, ultimo) = CalcularPrimeroUltimo(r, r.AlojamientoId, dia);

                    items.Add(new DesayunoItem
                    {
                        ReservaId     = r.Id,
                        NombreHuesped = r.NombreHuesped,
                        Unidad        = NombreAloj(r.Alojamiento),
                        Personas      = r.CantidadHuespedes,
                        Primero       = primero,
                        Ultimo        = ultimo,
                        Orden         = TierUnidad(r.Alojamiento)
                    });
                }
            }

            return items.OrderBy(i => i.Orden).ThenBy(i => i.Unidad).ToList();
        }

        var desayunoHoy    = ConstruirDesayuno(hoy);
        var desayunoManana = ConstruirDesayuno(manana);

        // ── Unidades libres / ocupadas hoy ────────────────────────────────────
        // Si un Apart está ocupado, sus habitaciones componentes se marcan como ocupadas.
        // Reserva grupal: TODAS sus unidades (no solo la representativa) cuentan como
        // ocupadas.
        var ocupadosHoyIds = activasHoy
            .SelectMany(r => r.EsGrupal && r.UnidadesGrupales.Count > 0
                ? r.UnidadesGrupales.Select(u => u.AlojamientoId)
                : new[] { r.AlojamientoId })
            .ToHashSet();

        var ocupadosExpandidos = new HashSet<int>(ocupadosHoyIds);
        foreach (var det in apartDetalles)
        {
            if (ocupadosHoyIds.Contains(det.AlojamientoApartId))           // Apart ocupado → habs ocupadas
            { ocupadosExpandidos.Add(det.AlojamientoHab1Id); ocupadosExpandidos.Add(det.AlojamientoHab2Id); }
            if (ocupadosHoyIds.Contains(det.AlojamientoHab1Id) ||          // Hab ocupada → Apart bloqueado
                ocupadosHoyIds.Contains(det.AlojamientoHab2Id))
            { ocupadosExpandidos.Add(det.AlojamientoApartId); }
        }

        var unidadesLibres   = alojamientos
            .Where(a => !ocupadosExpandidos.Contains(a.Id) && a.Tipo != TipoAlojamiento.Apart)
            .Select(a => a.Nombre)
            .ToList();
        var unidadesOcupadas = alojamientos
            .Where(a => ocupadosExpandidos.Contains(a.Id) && a.Tipo != TipoAlojamiento.Apart)
            .Select(a => a.Nombre)
            .ToList();

        // Mapa habId → reserva activa del Apart que la incluye (para limpieza diaria
        // cuando el Apart está reservado y sus habs individuales no tienen reserva propia).
        var habToApartActiva = new Dictionary<int, Reserva>();
        foreach (var det in apartDetalles)
        {
            var apartActiva = activasHoy.FirstOrDefault(r =>
                r.AlojamientoId == det.AlojamientoApartId ||
                (r.EsGrupal && r.UnidadesGrupales.Any(u => u.AlojamientoId == det.AlojamientoApartId)));
            if (apartActiva != null)
            {
                habToApartActiva[det.AlojamientoHab1Id] = apartActiva;
                habToApartActiva[det.AlojamientoHab2Id] = apartActiva;
            }
        }

        // ── Limpieza del día ──────────────────────────────────────────────────
        // Habitaciones que forman un Apart con reserva vigente hoy (incluye check-in y check-out del día).
        // Esas habitaciones no se listan por separado: sus tareas se muestran en la línea del Apart.
        var habsDeApartReservado = new HashSet<int>();
        foreach (var det in apartDetalles)
        {
            if (reservas.Any(r => PerteneceAReserva(r, det.AlojamientoApartId) && FI(r) <= hoy && FS(r) >= hoy))
            {
                habsDeApartReservado.Add(det.AlojamientoHab1Id);
                habsDeApartReservado.Add(det.AlojamientoHab2Id);
            }
        }

        List<string> NombresHabsDeApart(int apartId)
        {
            var det = apartDetalles.FirstOrDefault(d => d.AlojamientoApartId == apartId);
            if (det == null) return new List<string>();
            return new[] { det.AlojamientoHab1Id, det.AlojamientoHab2Id }
                .Select(id => alojamientos.FirstOrDefault(a => a.Id == id)?.Nombre)
                .Where(n => n != null)
                .Select(n => n!)
                .ToList();
        }

        // Primera pasada: tareas por unidad individual, detectando además a qué
        // reserva grupal (si la hay) pertenece esa unidad.
        var tareasPorUnidad = new List<(Alojamiento Aloj, List<string> Tareas, Reserva? ReservaGrupal)>();

        foreach (var aloj in alojamientos)
        {
            if (aloj.Tipo == TipoAlojamiento.Habitacion && habsDeApartReservado.Contains(aloj.Id))
                continue;

            var tareas = new List<string>();

            var checkOut = reservas.FirstOrDefault(r => PerteneceAReserva(r, aloj.Id) && FS(r) == hoy);
            var checkIn  = reservas.FirstOrDefault(r => PerteneceAReserva(r, aloj.Id) && FI(r) == hoy);
            var activa   = activasHoy.FirstOrDefault(r => PerteneceAReserva(r, aloj.Id));

            if (checkOut != null)
                tareas.Add("Limpieza profunda + cambio total de blancos — Checkout");

            if (checkIn != null && checkOut == null)
                tareas.Add("Preparación para ingreso (check-in)");

            if (activa != null)
            {
                var dias            = (hoy.ToDateTime(TimeOnly.MinValue) - activa.FechaIngreso.Date).Days;
                var diaEstadia      = dias + 1; // el día del check-in es el día 1
                var noches          = (activa.FechaSalida.Date - activa.FechaIngreso.Date).Days;
                var nochesRestantes = noches - dias; // incluye la noche de hoy
                bool esHotel        = aloj.Tipo == TipoAlojamiento.Habitacion || aloj.Tipo == TipoAlojamiento.Apart;

                // Limpiezas regulares
                if (esHotel && checkOut == null && checkIn == null)
                    tareas.Add("Limpieza regular diaria");

                if (aloj.Tipo == TipoAlojamiento.Cabaña && dias > 0 && diaEstadia % 3 == 0)
                    tareas.Add($"Limpieza regular (día {diaEstadia})");

                // Cambio de sábanas (reglamento del complejo)
                if (esHotel && dias > 0 && diaEstadia % 3 == 0 && nochesRestantes >= 4)
                    tareas.Add($"Consultar cambio de sábanas (día {diaEstadia})");

                if (aloj.Tipo == TipoAlojamiento.Cabaña && dias > 0 && diaEstadia % 6 == 0 && nochesRestantes >= 5)
                    tareas.Add($"Cambio de sábanas (día {diaEstadia})");
            }

            if (tareas.Count > 0)
            {
                // Misma prioridad que la redacción de tareas: checkout > checkin > activa.
                var reservaGrupal = checkOut?.EsGrupal == true ? checkOut
                                   : checkIn?.EsGrupal  == true ? checkIn
                                   : activa?.EsGrupal   == true ? activa
                                   : habToApartActiva.TryGetValue(aloj.Id, out var apartRes) && apartRes.EsGrupal ? apartRes
                                   : null;
                tareasPorUnidad.Add((aloj, tareas, reservaGrupal));
            }
        }

        // Segunda pasada: agrupar las unidades que pertenecen a una misma reserva
        // grupal en un único LimpiezaItem; el resto queda como unidad individual.
        var limpiezaItems = new List<LimpiezaItem>();
        var unidadesAgrupadas = new HashSet<int>();

        foreach (var (aloj, tareas, reservaGrupal) in tareasPorUnidad)
        {
            if (unidadesAgrupadas.Contains(aloj.Id)) continue;

            if (reservaGrupal != null)
            {
                var unidadesDelGrupo = tareasPorUnidad
                    .Where(x => x.ReservaGrupal?.Id == reservaGrupal.Id)
                    .ToList();

                foreach (var u in unidadesDelGrupo)
                    unidadesAgrupadas.Add(u.Aloj.Id);

                // Construir la lista de entradas respetando el orden de UnidadesGrupales
                // y agrupando las habs físicas bajo el Apart cuando corresponde.
                var unidades = new List<LimpiezaUnidadItem>();
                foreach (var unidadOrig in reservaGrupal.UnidadesGrupales)
                {
                    var alojOrig = unidadOrig.Alojamiento;
                    var det = apartDetalles.FirstOrDefault(d => d.AlojamientoApartId == alojOrig.Id);

                    if (det != null) // la unidad original es un Apart
                    {
                        if (unidadesDelGrupo.Any(x => x.Aloj.Id == alojOrig.Id))
                        {
                            var entryApart = unidadesDelGrupo.First(x => x.Aloj.Id == alojOrig.Id);
                            unidades.Add(new LimpiezaUnidadItem
                            {
                                NombreAlojamiento = alojOrig.Nombre,
                                Tareas            = entryApart.Tareas,
                                HabitacionesApart = NombresHabsDeApart(alojOrig.Id),
                            });
                        }
                    }
                    else
                    {
                        if (unidadesDelGrupo.Any(x => x.Aloj.Id == alojOrig.Id))
                        {
                            var entry = unidadesDelGrupo.First(x => x.Aloj.Id == alojOrig.Id);
                            unidades.Add(new LimpiezaUnidadItem
                            {
                                NombreAlojamiento = entry.Aloj.Nombre,
                                Tareas            = entry.Tareas,
                            });
                        }
                    }
                }

                limpiezaItems.Add(new LimpiezaItem
                {
                    EsGrupo                = true,
                    CantUnidadesOriginales = reservaGrupal.UnidadesGrupales.Count,
                    Unidades               = unidades,
                });
            }
            else
            {
                limpiezaItems.Add(new LimpiezaItem
                {
                    NombreAlojamiento = aloj.Nombre,
                    Tareas            = tareas,
                    HabitacionesApart = aloj.Tipo == TipoAlojamiento.Apart ? NombresHabsDeApart(aloj.Id) : new List<string>()
                });
                unidadesAgrupadas.Add(aloj.Id);
            }
        }

        // ── Pendientes a cobrar en 24 hs ─────────────────────────────────────
        var pendientes = reservas
            .Where(r => FS(r) == hoy || FS(r) == manana)
            .Select(r => new { r, saldo = r.MontoTotal - r.Pagos.Sum(p => p.Monto) })
            .Where(x => x.saldo > 0.01m)
            .OrderBy(x => FS(x.r))
            .ThenBy(x => x.r.Alojamiento.Nombre)
            .Select(x => new PendienteCobroItem
            {
                ReservaId         = x.r.Id,
                NombreHuesped     = x.r.NombreHuesped,
                NombreAlojamiento = NombreAloj(x.r.Alojamiento),
                FechaSalida       = FS(x.r),
                SaldoPendiente    = x.saldo,
                EsHoy             = FS(x.r) == hoy
            }).ToList();

        // ── Aires acondicionados — hoy ────────────────────────────────────────
        // Una cabaña está Activa si:
        //  (a) hoy tiene un día de aire tildado, o
        //  (b) ayer tenía un día tildado y todavía no pasó el horario de corte de
        //      hoy (10:00 si hoy es el checkout de la reserva que ocupa la cabaña,
        //      12:00 en cualquier otro caso).
        var ayer = hoy.AddDays(-1);
        var ahora = DateTime.Now;

        var diasAireHoyAyer = await _context.ReservaAireDias
            .Where(a => a.Fecha == hoy.ToDateTime(TimeOnly.MinValue)
                     || a.Fecha == ayer.ToDateTime(TimeOnly.MinValue))
            .ToListAsync();

        var cabanas = alojamientos.Where(a => a.Tipo == TipoAlojamiento.Cabaña).ToList();
        var airesHoy = new List<AireAcondicionadoHoyItem>();

        foreach (var cab in cabanas)
        {
            var reservaActiva = activasHoy.FirstOrDefault(r => PerteneceAReserva(r, cab.Id));

            bool tildadoHoy  = diasAireHoyAyer.Any(a => a.AlojamientoId == cab.Id && a.Fecha == hoy.ToDateTime(TimeOnly.MinValue));
            bool tildadoAyer = diasAireHoyAyer.Any(a => a.AlojamientoId == cab.Id && a.Fecha == ayer.ToDateTime(TimeOnly.MinValue));

            bool esCheckoutHoy = reservaActiva != null && FS(reservaActiva) == hoy;
            var horarioCorte   = esCheckoutHoy ? new TimeSpan(10, 0, 0) : new TimeSpan(12, 0, 0);
            bool dentroVentanaAyer = tildadoAyer && ahora.TimeOfDay < horarioCorte;

            bool activo = tildadoHoy || dentroVentanaAyer;

            airesHoy.Add(new AireAcondicionadoHoyItem
            {
                NombreCabana  = cab.Nombre,
                Activo        = activo,
                TieneReserva  = reservaActiva != null,
                NombreHuesped = reservaActiva?.NombreHuesped ?? string.Empty,
                ReservaId     = reservaActiva?.Id ?? 0
            });
        }

        var vm = new InicioViewModel
        {
            Hoy                      = hoy,
            Manana                   = manana,
            CheckInsHoy              = checkInsHoy,
            CheckOutsHoy             = checkOutsHoy,
            PlazasOcupadasHoy        = plazas,
            PlazasInvitacionHoy      = plazasInvitacion,
            ComensalesDesayunoHoy    = comensalesHoy,
            ComensalesDesayunoManana = comensales,
            ComensalesInvitacionHoy    = comensalesInvHoy,
            ComensalesInvitacionManana = comensalesInvManana,
            DesayunoHoy              = desayunoHoy,
            DesayunoManana           = desayunoManana,
            UnidadesLibresHoy        = unidadesLibres,
            UnidadesOcupadasHoy      = unidadesOcupadas,
            LimpiezaDelDia           = limpiezaItems,
            PendientesCobro          = pendientes,
            CheckInsManana           = checkInsManana,
            CheckOutsManana          = checkOutsManana,
            AiresAcondicionadosHoy   = airesHoy,
        };

        return View(vm);
    }

    private static int NumeroEnNombre(string nombre)
    {
        var m = Regex.Match(nombre, @"\d+");
        return m.Success ? int.Parse(m.Value) : 0;
    }
}
