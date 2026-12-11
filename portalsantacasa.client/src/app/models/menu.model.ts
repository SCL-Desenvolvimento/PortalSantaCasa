export const MENU_PERIOD_LABELS = {
  DiaTodo: 'Dia todo',
  Diurno: 'Até 18h',
  Janta: 'Janta a partir das 18h'
} as const;

export type MenuPeriod = keyof typeof MENU_PERIOD_LABELS;

export interface Menu {
  id?: number;
  diaDaSemana: string;
  periodo: MenuPeriod;
  titulo: string;
  descricao: string;
  imagemUrl: string;
}
