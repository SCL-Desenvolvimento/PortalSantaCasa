import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { RouterTestingModule } from '@angular/router/testing';
import { of } from 'rxjs';
import { strFromU8, unzipSync } from 'fflate';
import { SipatService } from '../../../core/services/sipat.service';
import { SipatVoterHistory } from '../../../models/sipat.model';
import { SipatVoterHistoryComponent } from './sipat-voter-history.component';

describe('SipatVoterHistoryComponent', () => {
  const election = { id: 7, title: 'SIPAT 2026', startsAtUtc: '2026-12-22T13:00:00Z', endsAtUtc: '2026-12-22T14:00:00Z' };
  const getVoterHistory = vi.fn();
  let fixture: ComponentFixture<SipatVoterHistoryComponent>;

  beforeEach(() => {
    getVoterHistory.mockReset();
    TestBed.configureTestingModule({ imports: [SipatVoterHistoryComponent, RouterTestingModule], providers: [
      { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ electionId: '7' })) } },
      { provide: SipatService, useValue: { getVoterHistory } }
    ] });
  });

  afterEach(() => vi.restoreAllMocks());

  function render(history: SipatVoterHistory): SipatVoterHistoryComponent {
    getVoterHistory.mockReturnValue(of(history));
    fixture = TestBed.createComponent(SipatVoterHistoryComponent);
    fixture.detectChanges();
    return fixture.componentInstance;
  }

  it('loads the specified edition and supports pagination and search by name, chapa and sector', () => {
    const voters = Array.from({ length: 26 }, (_, index) => ({ chapa: String(index + 1).padStart(5, '0'), name: `Colaborador ${index + 1}`, sector: 'Enfermagem' }));
    voters[25] = { chapa: '00026', name: 'José', sector: 'Radiologia' };
    const component = render({ election, voters, directoryUnavailable: false });
    expect(getVoterHistory).toHaveBeenCalledWith(7);
    expect(component.total).toBe(26);
    expect(component.visibleVoters.length).toBe(10);
    component.changePage(3);
    expect(component.visibleVoters.length).toBe(6);
    component.changePageSize(25);
    expect(component.currentPage).toBe(1);
    expect(component.visibleVoters.length).toBe(25);
    component.changePage(2);
    expect(component.visibleVoters.length).toBe(1);
    component.applyFilter('jose');
    expect(component.visibleVoters[0].chapa).toBe('00026');
    expect(component.currentPage).toBe(1);
    component.applyFilter('00001');
    expect(component.visibleVoters[0].chapa).toBe('00001');
    component.applyFilter('radiologia');
    expect(component.visibleVoters[0].name).toBe('José');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('José');
  });

  it('exports every matching voter across all pages as text in an XLSX file', async () => {
    const voters = Array.from({ length: 13 }, (_, index) => ({
      chapa: String(index + 1).padStart(5, '0'), name: `Colaborador ${index + 1}`, sector: 'Radiologia'
    }));
    voters[0].name = '=1+1';
    const component = render({ election, voters: [...voters, { chapa: '00999', name: 'Outro', sector: 'Enfermagem' }], directoryUnavailable: false });
    const createUrl = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:history-test');
    let fileName = '';
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      fileName = this.download;
    });
    component.applyFilter('Radiologia');
    component.changePage(2);
    await component.exportSpreadsheet();

    expect(component.exporting).toBe(false);
    expect(component.exportError).toBe('');
    expect(fileName).toBe('historico-sipat-2026.xlsx');
    const blob = createUrl.mock.calls[0][0] as Blob;
    expect(blob.type).toBe('application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
    const files = unzipSync(new Uint8Array(await blob.arrayBuffer()));
    const sheet = strFromU8(files['xl/worksheets/sheet1.xml']);
    const strings = files['xl/sharedStrings.xml'] ? strFromU8(files['xl/sharedStrings.xml']) : sheet;
    expect(sheet.match(/<row\b/g)).toHaveLength(14);
    expect(strings).toContain('Chapa (RE)');
    expect(strings).toContain('Nome do colaborador');
    expect(strings).toContain('Setor');
    for (const voter of voters) expect(strings).toContain(voter.chapa);
    expect(strings).not.toContain('00999');
    expect(strings).toContain('=1+1');
    expect(sheet).not.toContain('<f>');
  });

  it('does not export empty results and reports file generation failure', async () => {
    const component = render({ election, voters: [{ chapa: '00042', name: null, sector: null }], directoryUnavailable: true });
    const createUrl = vi.spyOn(URL, 'createObjectURL').mockImplementation(() => { throw new Error('falha'); });
    component.applyFilter('inexistente');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.history-export-btn').disabled).toBe(true);
    await component.exportSpreadsheet();
    expect(createUrl).not.toHaveBeenCalled();

    component.applyFilter('');
    await component.exportSpreadsheet();
    fixture.detectChanges();
    expect(component.exporting).toBe(false);
    expect(component.exportError).toContain('Não foi possível exportar');
  });

  it('displays the participation record even when TOTVS is unavailable', () => {
    const component = render({ election, voters: [{ chapa: '00042', name: null, sector: null }], directoryUnavailable: true });
    expect(component.total).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('00042');
    expect(fixture.nativeElement.textContent).toContain('TOTVS está indisponível');
    expect(fixture.nativeElement.textContent).toContain('Consulta indisponível');
  });
});
