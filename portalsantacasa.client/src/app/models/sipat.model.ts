export interface SipatCandidate {
  id: number;
  name: string;
  position: string;
  photoUrl: string;
}

export interface SipatAdminCandidate extends SipatCandidate {
  voteCount: number;
}

export interface SipatEmployee {
  chapa: string;
  name: string;
}

export interface SipatElection {
  id: number;
  title: string;
  startsAtUtc: string;
  endsAtUtc: string;
}

export interface SipatAdminElection extends SipatElection {
  status: 'scheduled' | 'open' | 'closed';
  candidateCount: number;
  voteCount: number;
}

export interface SipatElectionInput {
  title: string;
  startsAt: string;
  endsAt: string;
}

export interface SipatAvailability {
  election: SipatElection | null;
  serverTime: string;
  nextChangeAt: string | null;
}

export interface SipatVoterHistoryEntry {
  chapa: string;
  name: string | null;
  sector: string | null;
}

export interface SipatVoterHistory {
  election: SipatElection;
  voters: SipatVoterHistoryEntry[];
  directoryUnavailable: boolean;
}

const brasiliaDate = new Intl.DateTimeFormat('pt-BR', {
  timeZone: 'America/Sao_Paulo', dateStyle: 'short', timeStyle: 'short'
});
const brasiliaInput = new Intl.DateTimeFormat('sv-SE', {
  timeZone: 'America/Sao_Paulo', year: 'numeric', month: '2-digit', day: '2-digit',
  hour: '2-digit', minute: '2-digit', hourCycle: 'h23'
});

export function formatSipatDate(value: string): string { return brasiliaDate.format(new Date(value)); }

export function sipatDateInput(value: string): string {
  const parts = Object.fromEntries(brasiliaInput.formatToParts(new Date(value)).map(part => [part.type, part.value]));
  return `${parts['year']}-${parts['month']}-${parts['day']}T${parts['hour']}:${parts['minute']}`;
}
