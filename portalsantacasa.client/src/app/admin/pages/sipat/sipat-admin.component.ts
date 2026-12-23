import { Component, DestroyRef, ElementRef, inject, OnDestroy, OnInit, ViewChild } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { finalize } from 'rxjs';
import { ToastrService } from 'ngx-toastr';
import Swal from 'sweetalert2/dist/sweetalert2.esm.all.js';
import { AuthService } from '../../../core/services/auth.service';
import { SipatService, sipatErrorMessage } from '../../../core/services/sipat.service';
import { formatSipatDate, SipatAdminCandidate, SipatAdminElection, SipatElectionInput, sipatDateInput } from '../../../models/sipat.model';

@Component({
  selector: 'app-sipat-admin',
  imports: [FormsModule, RouterLink],
  templateUrl: './sipat-admin.component.html',
  styleUrl: './sipat-admin.component.css'
})
export class SipatAdminComponent implements OnInit, OnDestroy {
  private readonly destroyRef = inject(DestroyRef);
  private dialogTrigger: HTMLElement | null = null;
  private objectUrl: string | null = null;
  @ViewChild('candidateDialog') set candidateDialog(dialog: ElementRef<HTMLElement> | undefined) {
    if (dialog) dialog.nativeElement.querySelector<HTMLInputElement>('#candidate-name')?.focus();
    else this.dialogTrigger?.focus();
  }
  @ViewChild('electionDialog') set electionDialog(dialog: ElementRef<HTMLElement> | undefined) {
    if (dialog) dialog.nativeElement.querySelector<HTMLInputElement>('#election-title')?.focus();
    else this.dialogTrigger?.focus();
  }

  elections: SipatAdminElection[] = [];
  selectedElection: SipatAdminElection | null = null;
  electionsLoading = false;
  electionsError = false;
  showElectionForm = false;
  savingElection = false;
  deletingElectionId: number | null = null;
  editingElectionId: number | null = null;
  electionInput: SipatElectionInput = { title: '', startsAt: '', endsAt: '' };
  electionError = '';
  readonly formatDate = formatSipatDate;

  candidates: SipatAdminCandidate[] = [];
  search = '';
  loading = false;
  loadError = false;
  saving = false;
  deletingId: number | null = null;
  editingId: number | null = null;
  showForm = false;
  name = '';
  position = '';
  photo: File | null = null;
  previewUrl = '';
  previewFailed = false;
  formError = '';
  brokenPhotos = new Set<number>();

  constructor(readonly service: SipatService, private toastr: ToastrService, private auth: AuthService) {}

  ngOnInit(): void {
    this.loadElections();
    this.service.availability$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(availability => {
      if (!availability) return;
      const now = Date.parse(availability.serverTime);
      const updateStatus = (election: SipatAdminElection): SipatAdminElection => ({ ...election, status:
        now < Date.parse(election.startsAtUtc) ? 'scheduled' : now >= Date.parse(election.endsAtUtc) ? 'closed' : 'open' });
      this.elections = this.elections.map(updateStatus);
      if (this.selectedElection) this.selectedElection = updateStatus(this.selectedElection);
    });
  }
  ngOnDestroy(): void { this.revokePreview(); }

  get totalVotes(): number { return this.candidates.reduce((total, candidate) => total + candidate.voteCount, 0); }

  get canManageCandidates(): boolean {
    return this.selectedElection?.status === 'scheduled' && this.selectedElection.voteCount === 0;
  }

  get canDeleteElection(): boolean {
    return this.auth.getUserInfo('role')?.toLowerCase() === 'superadmin';
  }

  get filtered(): SipatAdminCandidate[] {
    const term = this.search.trim().toLocaleLowerCase('pt-BR');
    return this.candidates.filter(candidate => `${candidate.name} ${candidate.position}`.toLocaleLowerCase('pt-BR').includes(term));
  }

  statusLabel(election: SipatAdminElection): string {
    return { scheduled: 'Agendada', open: 'Aberta', closed: 'Encerrada' }[election.status];
  }

  loadElections(): void {
    if (this.electionsLoading) return;
    this.electionsLoading = true;
    this.electionsError = false;
    this.service.getAdminElections().pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.electionsLoading = false)).subscribe({
      next: elections => {
        this.elections = elections;
        if (this.selectedElection) this.selectedElection = elections.find(e => e.id === this.selectedElection?.id) ?? null;
      },
      error: () => this.electionsError = true
    });
  }

  openElection(election: SipatAdminElection): void {
    if (this.loading || this.saving || this.deletingId !== null || this.deletingElectionId !== null || this.showForm || this.showElectionForm) return;
    this.selectedElection = election;
    this.search = '';
    this.candidates = [];
    this.load();
  }

  backToElections(): void {
    if (this.loading || this.saving || this.deletingId !== null || this.showForm || this.showElectionForm) return;
    this.selectedElection = null;
    this.candidates = [];
    this.loadElections();
  }

  editElection(election?: SipatAdminElection): void {
    if (this.deletingElectionId !== null) return;
    this.dialogTrigger = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    this.editingElectionId = election?.id ?? null;
    this.electionInput = election ? { title: election.title, startsAt: sipatDateInput(election.startsAtUtc), endsAt: sipatDateInput(election.endsAtUtc) }
      : { title: '', startsAt: '', endsAt: '' };
    this.electionError = '';
    this.showElectionForm = true;
  }

  cancelElection(): void {
    if (!this.savingElection) this.showElectionForm = false;
  }

  saveElection(form: NgForm): void {
    if (this.savingElection) return;
    const data = { ...this.electionInput, title: this.electionInput.title.trim() };
    if (form.invalid || !data.title || !data.startsAt || !data.endsAt) {
      form.control.markAllAsTouched();
      this.electionError = 'Preencha o nome e o período da votação.';
      return;
    }
    if (data.endsAt <= data.startsAt) {
      this.electionError = 'O término deve ser posterior ao início da votação.';
      return;
    }
    this.electionError = '';
    this.savingElection = true;
    this.service.saveElection(data, this.editingElectionId).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.savingElection = false)).subscribe({
      next: election => {
        const isNew = this.editingElectionId === null;
        this.showElectionForm = false;
        if (isNew) this.openElection(election);
        else if (this.selectedElection?.id === election.id) this.selectedElection = election;
        this.loadElections();
        this.service.refreshAvailability();
        this.toastr.success('Votação salva com sucesso!');
      },
      error: (error: HttpErrorResponse) => this.electionError = sipatErrorMessage(error, 'Não foi possível salvar a votação. Tente novamente.')
    });
  }

  async removeElection(election: SipatAdminElection): Promise<void> {
    if (!this.canDeleteElection || this.deletingElectionId !== null || this.showElectionForm || this.electionsLoading) return;
    const result = await Swal.fire({
      title: 'Excluir votação definitivamente?',
      text: `A votação ${election.title} será excluída junto com todos os candidatos, fotos, resultados e histórico de participação. Esta ação é irreversível.`,
      icon: 'warning', showCancelButton: true, confirmButtonText: 'Excluir votação', cancelButtonText: 'Cancelar',
      confirmButtonColor: '#b6362d', focusCancel: true
    });
    if (!result.isConfirmed || !this.canDeleteElection || this.deletingElectionId !== null || this.showElectionForm || this.selectedElection) return;
    this.deletingElectionId = election.id;
    this.service.deleteElection(election.id).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.deletingElectionId = null)).subscribe({
      next: () => {
        this.elections = this.elections.filter(item => item.id !== election.id);
        this.loadElections();
        this.service.refreshAvailability();
        this.toastr.success('Votação e histórico excluídos com sucesso!');
      },
      error: (error: HttpErrorResponse) => {
        this.toastr.error(sipatErrorMessage(error, 'Não foi possível excluir a votação. Tente novamente.'));
        this.loadElections();
      }
    });
  }

  load(): void {
    if (this.loading || !this.selectedElection) return;
    const electionId = this.selectedElection.id;
    this.loading = true;
    this.loadError = false;
    this.service.getAdminCandidates(electionId).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.loading = false)).subscribe({
      next: candidates => { this.candidates = candidates; this.brokenPhotos.clear(); },
      error: () => this.loadError = true
    });
  }

  edit(candidate?: SipatAdminCandidate): void {
    if (!this.selectedElection || this.saving || this.deletingId !== null || (!candidate && !this.canManageCandidates)) return;
    this.dialogTrigger = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    this.revokePreview();
    this.editingId = candidate?.id ?? null;
    this.name = candidate?.name ?? '';
    this.position = candidate?.position ?? '';
    this.photo = null;
    this.previewUrl = candidate ? this.service.photoUrl(candidate.photoUrl) : '';
    this.previewFailed = false;
    this.formError = '';
    this.showForm = true;
  }

  cancel(): void {
    if (this.saving) return;
    this.showForm = false;
    this.revokePreview();
    this.photo = null;
    this.previewUrl = '';
    this.previewFailed = false;
  }

  selectPhoto(event: Event): void {
    const input = event.target as HTMLInputElement;
    const photo = input.files?.[0];
    if (!photo) return;
    this.formError = '';
    if (!/\.(jpe?g|png|gif|webp)$/i.test(photo.name) || photo.size === 0 || photo.size > 10 * 1024 * 1024) {
      this.formError = 'Selecione uma imagem JPG, PNG, GIF ou WEBP de até 10 MB.';
      input.value = '';
      return;
    }
    this.revokePreview();
    this.photo = photo;
    this.objectUrl = URL.createObjectURL(photo);
    this.previewUrl = this.objectUrl;
    this.previewFailed = false;
  }

  save(form: NgForm): void {
    if (this.saving || !this.selectedElection) return;
    if (this.editingId === null && !this.canManageCandidates) {
      this.formError = 'Não é possível adicionar candidatos após o início da votação.';
      return;
    }
    if (form.invalid || !this.name.trim() || !this.position.trim() || (this.editingId === null && !this.photo)) {
      form.control.markAllAsTouched();
      this.formError = 'Preencha o nome, o cargo e selecione a foto do candidato.';
      return;
    }
    const data = new FormData();
    data.append('name', this.name.trim());
    data.append('position', this.position.trim());
    if (this.photo) data.append('photo', this.photo);
    this.formError = '';
    this.saving = true;
    this.service.save(this.selectedElection.id, data, this.editingId).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.saving = false)).subscribe({
      next: () => {
        this.showForm = false;
        this.revokePreview();
        this.photo = null;
        this.previewUrl = '';
        this.previewFailed = false;
        this.load();
        this.loadElections();
        this.toastr.success('Candidato salvo com sucesso!');
      },
      error: (error: HttpErrorResponse) => {
        this.formError = sipatErrorMessage(error, 'Não foi possível salvar o candidato. Tente novamente.');
        if (error.error?.code === 'candidate_list_locked') this.loadElections();
      }
    });
  }

  async remove(candidate: SipatAdminCandidate): Promise<void> {
    if (!this.selectedElection || !this.canManageCandidates || this.deletingId !== null || candidate.voteCount > 0 || this.showForm) return;
    const electionId = this.selectedElection.id;
    const result = await Swal.fire({ title: 'Excluir candidato?', text: `${candidate.name} será removido da votação.`, icon: 'warning', showCancelButton: true, confirmButtonText: 'Excluir', cancelButtonText: 'Cancelar' });
    if (!result.isConfirmed || this.selectedElection?.id !== electionId || this.deletingId !== null || this.showForm) return;
    if (!this.canManageCandidates) {
      this.toastr.error('Não é possível excluir candidatos após o início da votação.');
      return;
    }
    this.deletingId = candidate.id;
    this.service.delete(electionId, candidate.id).pipe(takeUntilDestroyed(this.destroyRef), finalize(() => this.deletingId = null)).subscribe({
      next: () => { this.load(); this.loadElections(); this.toastr.success('Candidato excluído.'); },
      error: (error: HttpErrorResponse) => { this.toastr.error(sipatErrorMessage(error, 'Não foi possível excluir o candidato.')); this.load(); this.loadElections(); }
    });
  }

  onDialogKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape') { event.preventDefault(); if (this.showElectionForm) this.cancelElection(); else this.cancel(); return; }
    if (event.key !== 'Tab') return;
    const dialog = event.currentTarget as HTMLElement;
    const controls = Array.from(dialog.querySelectorAll<HTMLElement>('button, input'))
      .filter(control => !control.matches(':disabled') && control.getClientRects().length > 0);
    const first = controls[0];
    const last = controls[controls.length - 1];
    if (!first) { event.preventDefault(); dialog.focus(); return; }
    if (event.shiftKey && (document.activeElement === first || document.activeElement === dialog)) {
      event.preventDefault(); last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault(); first.focus();
    }
  }

  private revokePreview(): void {
    if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
    this.objectUrl = null;
  }
}
