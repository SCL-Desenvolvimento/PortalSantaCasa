import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { RouterTestingModule } from '@angular/router/testing';
import { of } from 'rxjs';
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

  it('displays the participation record even when TOTVS is unavailable', () => {
    const component = render({ election, voters: [{ chapa: '00042', name: null, sector: null }], directoryUnavailable: true });
    expect(component.total).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('00042');
    expect(fixture.nativeElement.textContent).toContain('TOTVS está indisponível');
    expect(fixture.nativeElement.textContent).toContain('Consulta indisponível');
  });
});
