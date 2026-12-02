using EasyMenu.Reservas.API.Utilities;

namespace EasyMenu.Reservas.API.Models
{
    public class Mesa
    {
        public int Id { get; set; }

        public int Numero { get; set; }

        public int Capacidad { get; set; }

        public bool Activa { get; set; } = true;

        public DateTime FechaCreacion { get; set; } = RelojElSalvador.Ahora;

        public ICollection<Reserva> Reservas { get; set; } = new List<Reserva>();
    }
}