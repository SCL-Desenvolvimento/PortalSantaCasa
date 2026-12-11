namespace PortalSantaCasa.Server.Entities
{
    public class Menu
    {
        public int Id { get; set; }
        public string DiaDaSemana { get; set; } = null!;
        public string Periodo { get; set; } = MenuPeriod.DiaTodo;
        public string Titulo { get; set; } = null!;
        public string Descricao { get; set; } = null!;
        public string ImagemUrl { get; set; } = null!;
    }

    public static class MenuPeriod
    {
        public const string DiaTodo = "DiaTodo";
        public const string Diurno = "Diurno";
        public const string Janta = "Janta";
        public const string Pattern = DiaTodo + "|" + Diurno + "|" + Janta;
    }
}
