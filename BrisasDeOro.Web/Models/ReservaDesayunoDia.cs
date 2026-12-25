namespace BrisasDeOro.Web.Models;

// Mañana de desayuno de una reserva con "Desayuno parcial".
// Una fila por unidad y por mañana tildada. MontoDia = desayuno de toda la unidad ese día.
public class ReservaDesayunoDia
{
    public int Id { get; set; }

    public int ReservaId { get; set; }
    public Reserva Reserva { get; set; } = null!;

    public int AlojamientoId { get; set; }
    public Alojamiento Alojamiento { get; set; } = null!;

    public DateTime Fecha { get; set; }      // fecha de la MAÑANA del desayuno
    public decimal MontoDia { get; set; }    // adicional de la unidad ese día
}
