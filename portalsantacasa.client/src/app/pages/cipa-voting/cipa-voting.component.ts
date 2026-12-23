import { Component, DestroyRef, ElementRef, inject, OnInit, ViewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { finalize, timeout } from 'rxjs';
import { CipaService, cipaErrorMessage } from '../../core/services/cipa.service';
import { formatCipaDate, CipaAvailability, CipaCandidate, CipaElection, CipaEmployee } from '../../models/cipa.model';

@Component({
  selector: 'app-cipa-voting',
  imports: [FormsModule],
  templateUrl: './cipa-voting.component.html',
  styleUrl: './cipa-voting.component.css'
})
export class CipaVotingComponent implements OnInit {
  private readonly destroyRef = inject(DestroyRef);
  private flowVersion = 0;
  private focusChapa = false;
  @ViewChild('chapaInput') set chapaInput(input: ElementRef<HTMLInputElement> | undefined) {
    if (input && this.focusChapa) {
      this.focusChapa = false;
      input.nativeElement.focus();
    }
  }
  @ViewChild('stateHeading') set stateHeading(heading: ElementRef<HTMLElement> | undefined) {
    heading?.nativeElement.focus();
  }

  chapa = '';
  activeElection: CipaElection | null = null;
  flowElection: CipaElection | null = null;
  availabilityLoaded = false;
  availabilityError = false;
  readonly formatDate = formatCipaDate;
  employee: CipaEmployee | null = null;
  candidates: CipaCandidate[] = [];
  selectedId: number | null = null;
  state: 'identify' | 'vote' | 'success' | 'already-voted' = 'identify';
  identifying = false;
  loadingCandidates = false;
  candidatesError = false;
  submitting = false;
  errorMessage = '';
  brokenPhotos = new Set<number>();

  constructor(readonly service: CipaService) {}

  ngOnInit(): void {
    this.service.availability$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(status => this.updateAvailability(status));
  }

  get title(): string { return this.flowElection?.title ?? this.activeElection?.title ?? 'Votação CIPA'; }

  private updateAvailability(status: CipaAvailability | null): void {
    const previousId = this.activeElection?.id;
    this.activeElection = status?.election ?? null;
    this.availabilityLoaded = true;
    this.availabilityError = status === null;
    if (this.flowElection?.id === this.activeElection?.id) this.flowElection = this.activeElection;
    if (previousId !== this.activeElection?.id && !this.submitting && this.state !== 'success') this.resetFlow();
  }

  identify(): void {
    if (this.identifying || !this.activeElection) return;
    const chapa = this.chapa.trim();
    this.errorMessage = '';
    if (!/^[0-9]{1,50}$/.test(chapa)) {
      this.errorMessage = 'Informe uma chapa válida, somente com números.';
      return;
    }

    this.flowElection = this.activeElection;
    const electionId = this.activeElection.id;
    const version = this.flowVersion;
    this.identifying = true;
    this.service.identify(electionId, chapa).pipe(timeout(35000), takeUntilDestroyed(this.destroyRef), finalize(() => {
      if (version === this.flowVersion) this.identifying = false;
    })).subscribe({
      next: employee => {
        if (version !== this.flowVersion) return;
        this.employee = employee;
        this.chapa = '';
        this.state = 'vote';
        this.loadCandidates();
      },
      error: (error: HttpErrorResponse) => {
        if (version === this.flowVersion) this.handleVoteError(error, 'Não foi possível consultar o RH. Tente novamente.');
      }
    });
  }

  loadCandidates(): void {
    if (!this.activeElection || this.flowElection?.id !== this.activeElection.id) return;
    const electionId = this.activeElection.id;
    const version = this.flowVersion;
    this.loadingCandidates = true;
    this.candidatesError = false;
    this.candidates = [];
    this.selectedId = null;
    this.service.getCandidates(electionId).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => {
      if (version === this.flowVersion) this.loadingCandidates = false;
    })).subscribe({
      next: candidates => {
        if (version !== this.flowVersion) return;
        this.candidates = candidates; this.brokenPhotos.clear();
      },
      error: (error: HttpErrorResponse) => {
        if (version !== this.flowVersion) return;
        if (error.error?.code === 'election_closed') this.handleVoteError(error, 'Votação encerrada.');
        else this.candidatesError = true;
      }
    });
  }

  vote(): void {
    if (this.submitting || !this.activeElection || this.activeElection.id !== this.flowElection?.id || !this.employee || this.selectedId === null || !this.candidates.some(c => c.id === this.selectedId)) return;
    this.errorMessage = '';
    this.submitting = true;
    this.service.vote(this.activeElection.id, this.employee.chapa, this.selectedId).pipe(timeout(45000), takeUntilDestroyed(this.destroyRef), finalize(() => this.submitting = false)).subscribe({
      next: () => this.finish('success'),
      error: (error: HttpErrorResponse) => {
        if (this.activeElection?.id !== this.flowElection?.id) {
          this.resetFlow();
          return;
        }
        this.handleVoteError(error, 'Não foi possível confirmar o voto. Tente novamente.');
        if (error.error?.code === 'candidate_not_found') this.loadCandidates();
      }
    });
  }

  reset(): void {
    if (this.submitting || this.identifying || this.loadingCandidates) return;
    this.resetFlow();
    this.focusChapa = !!this.activeElection;
    if (!this.activeElection) this.service.refreshAvailability();
  }

  private resetFlow(): void {
    this.flowVersion++;
    this.identifying = false;
    this.loadingCandidates = false;
    this.clearSelection();
    this.flowElection = null;
    this.errorMessage = '';
    this.state = 'identify';
  }

  private finish(state: 'success' | 'already-voted'): void {
    this.clearSelection();
    this.errorMessage = '';
    this.state = state;
  }

  private clearSelection(): void {
    this.chapa = '';
    this.employee = null;
    this.selectedId = null;
    this.candidates = [];
    this.brokenPhotos.clear();
  }

  private handleVoteError(error: HttpErrorResponse, fallback: string): void {
    if (error.error?.code === 'already_voted') this.finish('already-voted');
    else if (error.error?.code === 'election_closed') {
      this.activeElection = null;
      this.resetFlow();
      this.service.refreshAvailability();
    }
    else this.errorMessage = cipaErrorMessage(error, fallback);
  }
}
