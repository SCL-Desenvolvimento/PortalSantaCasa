import { Component, DestroyRef, inject, OnInit } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, finalize, of, startWith, Subject, switchMap } from 'rxjs';
import { SipatService, sipatErrorMessage } from '../../../core/services/sipat.service';
import { formatSipatDate, SipatVoterHistory, SipatVoterHistoryEntry } from '../../../models/sipat.model';

@Component({
  selector: 'app-sipat-voter-history',
  imports: [FormsModule, RouterLink],
  templateUrl: './sipat-voter-history.component.html',
  styleUrl: './sipat-voter-history.component.css'
})
export class SipatVoterHistoryComponent implements OnInit {
  private readonly destroyRef = inject(DestroyRef);
  private readonly refresh = new Subject<void>();
  readonly pageSizes = [10, 25, 50];
  pageSize = 10;
  readonly formatDate = formatSipatDate;
  history: SipatVoterHistory | null = null;
  filteredVoters: SipatVoterHistoryEntry[] = [];
  search = '';
  currentPage = 1;
  loading = true;
  errorMessage = '';
  exporting = false;
  exportError = '';

  constructor(private route: ActivatedRoute, private service: SipatService) {}

  ngOnInit(): void {
    this.route.paramMap.pipe(
      switchMap(params => {
        const electionId = Number(params.get('electionId'));
        this.search = '';
        return this.refresh.pipe(startWith(undefined), switchMap(() => {
          this.loading = true;
          this.errorMessage = '';
          this.exportError = '';
          this.history = null;
          this.filteredVoters = [];
          if (!Number.isInteger(electionId) || electionId <= 0) {
            this.errorMessage = 'Votação inválida.';
            this.loading = false;
            return of(null);
          }
          return this.service.getVoterHistory(electionId).pipe(
            catchError((error: HttpErrorResponse) => {
              this.errorMessage = sipatErrorMessage(error, 'Não foi possível carregar o histórico de votação. Tente novamente.');
              return of(null);
            }),
            finalize(() => this.loading = false)
          );
        }));
      }),
      takeUntilDestroyed(this.destroyRef)
    ).subscribe(history => {
      this.history = history;
      if (history) {
        history.voters.sort((left, right) => (left.name ?? left.chapa).localeCompare(right.name ?? right.chapa, 'pt-BR') || left.chapa.localeCompare(right.chapa));
      }
      this.applyFilter(this.search);
    });
  }

  load(): void { this.refresh.next(); }

  get total(): number { return this.history?.voters.length ?? 0; }
  get totalPages(): number { return Math.max(1, Math.ceil(this.filteredVoters.length / this.pageSize)); }
  get visibleVoters(): SipatVoterHistoryEntry[] {
    return this.filteredVoters.slice((this.currentPage - 1) * this.pageSize, this.currentPage * this.pageSize);
  }

  get firstVisible(): number { return this.filteredVoters.length ? (this.currentPage - 1) * this.pageSize + 1 : 0; }
  get lastVisible(): number { return Math.min(this.currentPage * this.pageSize, this.filteredVoters.length); }

  applyFilter(value: string): void {
    this.search = value;
    const term = this.normalize(value.trim());
    this.filteredVoters = (this.history?.voters ?? []).filter(voter =>
      this.normalize(`${voter.chapa} ${voter.name ?? ''} ${voter.sector ?? ''}`).includes(term));
    this.currentPage = 1;
  }

  changePage(page: number): void {
    if (page >= 1 && page <= this.totalPages) this.currentPage = page;
  }

  changePageSize(size: number): void {
    if (!this.pageSizes.includes(size)) return;
    this.pageSize = size;
    this.currentPage = 1;
  }

  voterName(voter: SipatVoterHistoryEntry): string {
    return voter.name || (this.history?.directoryUnavailable ? 'Consulta indisponível' : 'Cadastro não identificado no RH');
  }

  async exportSpreadsheet(): Promise<void> {
    if (!this.history || this.loading || this.exporting || !this.filteredVoters.length) return;
    this.exporting = true;
    this.exportError = '';
    const title = this.normalize(this.history.election.title).replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
    const fileName = `historico-${title || `votacao-${this.history.election.id}`}.xlsx`;
    const rows = this.filteredVoters.map(voter => [voter.chapa, this.voterName(voter), voter.sector || '—']
      .map(value => ({ value, type: String })));
    const header = ['Chapa (RE)', 'Nome do colaborador', 'Setor']
      .map(value => ({ value, type: String, fontWeight: 'bold' as const, backgroundColor: '#e6f3f8' }));

    try {
      const { default: writeExcelFile } = await import('write-excel-file/browser');
      await writeExcelFile([header, ...rows], {
        sheet: 'Participantes', columns: [{ width: 18 }, { width: 46 }, { width: 32 }]
      }).toFile(fileName);
    } catch {
      this.exportError = 'Não foi possível exportar a planilha. Tente novamente.';
    } finally {
      this.exporting = false;
    }
  }

  private normalize(value: string): string { return value.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLocaleLowerCase('pt-BR'); }
}
