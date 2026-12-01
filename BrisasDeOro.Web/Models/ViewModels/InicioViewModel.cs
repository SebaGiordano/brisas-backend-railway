namespace BrisasDeOro.Web.Models.ViewModels;

public class InicioViewModel
{
    public DateOnly Hoy    { get; init; }
    public DateOnly Manana { get; init; }

    // Hoy
    public List<MovimientoItem>     CheckInsHoy            { get; init; } = new();
    public List<MovimientoItem>     CheckOutsHoy           { get; init; } = new();
    public int                      PlazasOcupadasHoy        { get; init; }
    public int                      PlazasInvitacionHoy      { get; init; }
    public int                      ComensalesDesayunoHoy    { get; init; }
    public int                      ComensalesDesayunoManana { get; init; }
    public int                      ComensalesInvitacionHoy    { get; init; }
    public int                      ComensalesInvitacionManana { get; init; }
    public List<DesayunoItem>       DesayunoHoy            { get; init; } = new();
    public List<DesayunoItem>       DesayunoManana         { get; init; } = new();
    public List<string>             UnidadesLibresHoy      { get; init; } = new();
    public List<string>             UnidadesOcupadasHoy    { get; init; } = new();
    public List<LimpiezaItem>       LimpiezaDelDia         { get; init; } = new();
    public List<PendienteCobroItem> PendientesCobro        { get; init; } = new();
    public List<AireAcondicionadoHoyItem> AiresAcondicionadosHoy { get; init; } = new();

    // Mañana
    public List<MovimientoItem> CheckInsManana  { get; init; } = new();
    public List<MovimientoItem> CheckOutsManana { get; init; } = new();
}

public class MovimientoItem
{
    public string       NombreHuesped           { get; init; } = string.Empty;
    public string       NombreAlojamiento       { get; init; } = string.Empty;
    public int          ReservaId               { get; init; }

    // Reserva grupal: cuando EsGrupal es true, NombreAlojamiento se ignora y
    // se muestra en su lugar la lista de unidades individuales del grupo.
    public bool         EsGrupal                { get; init; }
    public List<string> NombresUnidadesGrupales { get; init; } = new();
}

public class LimpiezaItem
{
    // Unidad individual (no agrupada)
    public string       NombreAlojamiento { get; init; } = string.Empty;
    public List<string> Tareas            { get; init; } = new();

    // Reserva grupal: cuando EsGrupo es true, se ignoran NombreAlojamiento/Tareas
    // y se usa Unidades, con una entrada por cada unidad del grupo.
    public bool                      EsGrupo                { get; init; }
    public int                       CantUnidadesOriginales { get; init; }
    public List<LimpiezaUnidadItem>  Unidades               { get; init; } = new();

    // Solo para Apart: nombres de las habitaciones que lo forman (se muestran como referencia, sin tareas)
    public List<string> HabitacionesApart { get; init; } = new();
}

public class LimpiezaUnidadItem
{
    public string       NombreAlojamiento { get; init; } = string.Empty;
    public List<string> Tareas            { get; init; } = new();

    // Para subgrupos de Apart dentro de un grupal:
    // EsSubtituloApart = fila de encabezado "Apart X" (span 2 columnas).
    // EsHabDeApart = habitación física indentada bajo ese Apart.
    public bool EsSubtituloApart { get; init; }
    public bool EsHabDeApart     { get; init; }

    // Solo para Apart: nombres de las habitaciones que lo forman (se muestran como referencia, sin tareas)
    public List<string> HabitacionesApart { get; init; } = new();
}

public class PendienteCobroItem
{
    public int      ReservaId         { get; init; }
    public string   NombreHuesped     { get; init; } = string.Empty;
    public string   NombreAlojamiento { get; init; } = string.Empty;
    public DateOnly FechaSalida       { get; init; }
    public decimal  SaldoPendiente    { get; init; }
    public bool     EsHoy             { get; init; }
}

public class DesayunoItem
{
    public int     ReservaId     { get; init; }
    public string  NombreHuesped { get; init; } = string.Empty;
    public string  Unidad        { get; init; } = string.Empty;
    public int     Personas      { get; init; }
    public bool    Primero       { get; init; }
    public bool    Ultimo        { get; init; }
    public int     Orden         { get; init; }
}

public class AireAcondicionadoHoyItem
{
    public string NombreCabana  { get; init; } = string.Empty;
    public bool   Activo        { get; init; }
    public bool   TieneReserva  { get; init; }
    public string NombreHuesped { get; init; } = string.Empty;
    public int    ReservaId     { get; init; }
}
