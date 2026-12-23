import { Injectable } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { catchError, concat, expand, map, merge, Observable, of, shareReplay, Subject, switchMap, timeout, timer } from 'rxjs';
import { environment } from '../../../environments/environment';
import { CipaAdminCandidate, CipaAdminElection, CipaAvailability, CipaCandidate, CipaElectionInput, CipaEmployee, CipaVoterHistory } from '../../models/cipa.model';

@Injectable({ providedIn: 'root' })
export class CipaService {
  private readonly apiUrl = `${environment.apiUrl}/cipa`;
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

  private fetchAvailability(): Observable<CipaAvailability | null> {
    return this.http.get<CipaAvailability>(`${this.apiUrl}/status`).pipe(timeout(10000), catchError(() => of(null)));
  }

  private nextStatusCheck(status: CipaAvailability | null): number {
    const remaining = status?.nextChangeAt ? Date.parse(status.nextChangeAt) - Date.parse(status.serverTime) : 15000;
    return Math.max(250, Math.min(15000, remaining));
  }

  getCandidates(electionId: number): Observable<CipaCandidate[]> {
    return this.http.get<CipaCandidate[]>(`${this.apiUrl}/elections/${electionId}/candidates`);
  }

  identify(electionId: number, chapa: string): Observable<CipaEmployee> {
    return this.http.post<CipaEmployee>(`${this.apiUrl}/identify`, { electionId, chapa });
  }

  vote(electionId: number, chapa: string, candidateId: number): Observable<void> {
    return this.http.post<void>(`${this.apiUrl}/vote`, { electionId, chapa, candidateId });
  }

  getAdminElections(): Observable<CipaAdminElection[]> {
    return this.http.get<CipaAdminElection[]>(`${this.apiUrl}/admin/elections`);
  }

  saveElection(election: CipaElectionInput, id: number | null): Observable<CipaAdminElection> {
    const url = `${this.apiUrl}/admin/elections`;
    return id === null ? this.http.post<CipaAdminElection>(url, election)
      : this.http.put<CipaAdminElection>(`${url}/${id}`, election);
  }

  deleteElection(electionId: number): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/admin/elections/${electionId}`);
  }

  getAdminCandidates(electionId: number): Observable<CipaAdminCandidate[]> {
    return this.http.get<CipaAdminCandidate[]>(`${this.apiUrl}/admin/elections/${electionId}/candidates`);
  }

  getVoterHistory(electionId: number): Observable<CipaVoterHistory> {
    return this.http.get<CipaVoterHistory>(`${this.apiUrl}/admin/elections/${electionId}/voters`);
  }

  save(electionId: number, candidate: FormData, id: number | null): Observable<CipaAdminCandidate> {
    const url = `${this.apiUrl}/admin/elections/${electionId}/candidates`;
    return id === null ? this.http.post<CipaAdminCandidate>(url, candidate)
      : this.http.put<CipaAdminCandidate>(`${url}/${id}`, candidate);
  }

  delete(electionId: number, id: number): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/admin/elections/${electionId}/candidates/${id}`);
  }

  photoUrl(path: string): string { return `${environment.serverUrl}${path}`; }
}

export function cipaErrorMessage(error: HttpErrorResponse, fallback: string): string {
  if (error.status === 429) return 'Muitas tentativas. Aguarde um momento e tente novamente.';
  return typeof error.error?.error === 'string' ? error.error.error : fallback;
}
