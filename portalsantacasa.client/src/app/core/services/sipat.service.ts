import { Injectable } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { catchError, concat, expand, map, merge, Observable, of, shareReplay, Subject, switchMap, timeout, timer } from 'rxjs';
import { environment } from '../../../environments/environment';
import { SipatAdminCandidate, SipatAdminElection, SipatAvailability, SipatCandidate, SipatElectionInput, SipatEmployee, SipatVoterHistory } from '../../models/sipat.model';

@Injectable({ providedIn: 'root' })
export class SipatService {
  private readonly apiUrl = `${environment.apiUrl}/sipat`;
  private readonly refreshStatus = new Subject<void>();

  readonly availability$ = merge(of(undefined), this.refreshStatus).pipe(
    switchMap(() => this.fetchAvailability().pipe(
      expand(status => timer(this.nextStatusCheck(status)).pipe(switchMap(() => this.fetchAvailability())))
    )),
    switchMap(status => status?.election
      ? concat(of(status), timer(Math.max(0, Date.parse(status.election.endsAtUtc) - Date.parse(status.serverTime)))
        .pipe(map(() => ({ ...status, election: null, serverTime: status.election!.endsAtUtc }))))
      : of(status)),
    shareReplay({ bufferSize: 1, refCount: true })
  );

  constructor(private http: HttpClient) {}

  refreshAvailability(): void { this.refreshStatus.next(); }

  private fetchAvailability(): Observable<SipatAvailability | null> {
    return this.http.get<SipatAvailability>(`${this.apiUrl}/status`).pipe(timeout(10000), catchError(() => of(null)));
  }

  private nextStatusCheck(status: SipatAvailability | null): number {
    const remaining = status?.nextChangeAt ? Date.parse(status.nextChangeAt) - Date.parse(status.serverTime) : 15000;
    return Math.max(250, Math.min(15000, remaining));
  }

  getCandidates(electionId: number): Observable<SipatCandidate[]> {
    return this.http.get<SipatCandidate[]>(`${this.apiUrl}/elections/${electionId}/candidates`);
  }

  identify(electionId: number, chapa: string): Observable<SipatEmployee> {
    return this.http.post<SipatEmployee>(`${this.apiUrl}/identify`, { electionId, chapa });
  }

  vote(electionId: number, chapa: string, candidateId: number): Observable<void> {
    return this.http.post<void>(`${this.apiUrl}/vote`, { electionId, chapa, candidateId });
  }

  getAdminElections(): Observable<SipatAdminElection[]> {
    return this.http.get<SipatAdminElection[]>(`${this.apiUrl}/admin/elections`);
  }

  saveElection(election: SipatElectionInput, id: number | null): Observable<SipatAdminElection> {
    const url = `${this.apiUrl}/admin/elections`;
    return id === null ? this.http.post<SipatAdminElection>(url, election)
      : this.http.put<SipatAdminElection>(`${url}/${id}`, election);
  }

  deleteElection(electionId: number): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/admin/elections/${electionId}`);
  }

  getAdminCandidates(electionId: number): Observable<SipatAdminCandidate[]> {
    return this.http.get<SipatAdminCandidate[]>(`${this.apiUrl}/admin/elections/${electionId}/candidates`);
  }

  getVoterHistory(electionId: number): Observable<SipatVoterHistory> {
    return this.http.get<SipatVoterHistory>(`${this.apiUrl}/admin/elections/${electionId}/voters`);
  }

  save(electionId: number, candidate: FormData, id: number | null): Observable<SipatAdminCandidate> {
    const url = `${this.apiUrl}/admin/elections/${electionId}/candidates`;
    return id === null ? this.http.post<SipatAdminCandidate>(url, candidate)
      : this.http.put<SipatAdminCandidate>(`${url}/${id}`, candidate);
  }

  delete(electionId: number, id: number): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/admin/elections/${electionId}/candidates/${id}`);
  }

  photoUrl(path: string): string { return `${environment.serverUrl}${path}`; }
}

export function sipatErrorMessage(error: HttpErrorResponse, fallback: string): string {
  if (error.status === 429) return 'Muitas tentativas. Aguarde um momento e tente novamente.';
  return typeof error.error?.error === 'string' ? error.error.error : fallback;
}
