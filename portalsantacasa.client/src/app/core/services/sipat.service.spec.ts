import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { SipatService } from './sipat.service';
import { environment } from '../../../environments/environment';
import { SipatAvailability, SipatElection } from '../../models/sipat.model';

describe('SipatService', () => {
  const base = `${environment.apiUrl}/sipat`;
  let service: SipatService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(SipatService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => { http.verify(); vi.useRealTimers(); });

  it('shares the schedule and hides a closing election while refreshing at the exact boundary', () => {
    vi.useFakeTimers();
    const election: SipatElection = { id: 1, title: 'SIPAT 2026', startsAtUtc: '2026-12-22T13:00:00Z', endsAtUtc: '2026-12-22T14:00:00Z' };
    const seen: (SipatAvailability | null)[] = [];
    const first = service.availability$.subscribe(status => seen.push(status));
    const second = service.availability$.subscribe();
    http.expectOne(`${base}/status`).flush({ election: null, serverTime: '2026-12-22T12:59:59Z', nextChangeAt: election.startsAtUtc });
    expect(seen.at(-1)?.election).toBeNull();

    vi.advanceTimersByTime(1000);
    http.expectOne(`${base}/status`).flush({ election, serverTime: '2026-12-22T13:59:59Z', nextChangeAt: election.endsAtUtc });
    expect(seen.at(-1)?.election?.id).toBe(1);

    vi.advanceTimersByTime(1000);
    expect(seen.at(-1)?.election).toBeNull();
    http.expectOne(`${base}/status`).flush({ election: null, serverTime: election.endsAtUtc, nextChangeAt: null });
    first.unsubscribe();
    second.unsubscribe();
  });

  it('includes the selected election in identification, ballot and vote requests', () => {
    service.identify(2, '00012').subscribe();
    const identity = http.expectOne(`${base}/identify`);
    expect(identity.request.body).toEqual({ electionId: 2, chapa: '00012' });
    identity.flush({ chapa: '00012', name: 'Colaborador' });
    service.getCandidates(2).subscribe();
    http.expectOne(`${base}/elections/2/candidates`).flush([]);
    service.vote(2, '00012', 9).subscribe();
    const vote = http.expectOne(`${base}/vote`);
    expect(vote.request.body).toEqual({ electionId: 2, chapa: '00012', candidateId: 9 });
    vote.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('requests the participation history for the selected election through the administrative API', () => {
    service.getVoterHistory(7).subscribe();
    const request = http.expectOne(`${base}/admin/elections/7/voters`);
    expect(request.request.method).toBe('GET');
    request.flush({ election: { id: 7, title: 'SIPAT 2026' }, voters: [], directoryUnavailable: false });
  });

  it('deletes the selected election through the administrative API', () => {
    service.deleteElection(7).subscribe();
    const request = http.expectOne(`${base}/admin/elections/7`);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, { status: 204, statusText: 'No Content' });
  });
});
