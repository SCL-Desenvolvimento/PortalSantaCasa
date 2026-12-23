export interface CipaCandidate {
  id: number;
  name: string;
  position: string;
  photoUrl: string;
}

export interface CipaAdminCandidate extends CipaCandidate {
  voteCount: number;
}

export interface CipaEmployee {
  chapa: string;
  name: string;
}

export interface CipaElection {
  id: number;
  title: string;
  startsAtUtc: string;
  endsAtUtc: string;
}

export interface CipaAdminElection extends CipaElection {
  status: 'scheduled' | 'open' | 'closed';
  candidateCount: number;
  voteCount: number;
}

export interface CipaElectionInput {
  title: string;
  startsAt: string;
  endsAt: string;
}

export interface CipaAvailability {
  election: CipaElection | null;
  serverTime: string;
  nextChangeAt: string | null;
}

export interface CipaVoterHistoryEntry {
  chapa: string;
  name: string | null;
  sector: string | null;
}

export interface CipaVoterHistory {
  election: CipaElection;
  voters: CipaVoterHistoryEntry[];
  directoryUnavailable: boolean;
}

const brasiliaDate = new Intl.DateTimeFormat('pt-BR', {
  timeZone: 'America/Sao_Paulo', dateStyle: 'short', timeStyle: 'short'
});
const brasiliaInput = new Intl.DateTimeFormat('sv-SE', {
  timeZone: 'America/Sao_Paulo', year: 'numeric', month: '2-digit', day: '2-digit',
  hour: '2-digit', minute: '2-digit', hourCycle: 'h23'
});

export function formatCipaDate(value: string): string { return brasiliaDate.format(new Date(value)); }

export function cipaDateInput(value: string): string {
  const parts = Object.fromEntries(brasiliaInput.formatToParts(new Date(value)).map(part => [part.type, part.value]));
  return `${parts['year']}-${parts['month']}-${parts['day']}T${parts['hour']}:${parts['minute']}`;
}
