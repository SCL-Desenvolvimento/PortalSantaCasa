import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NgForm } from '@angular/forms';
import { RouterTestingModule } from '@angular/router/testing';
import { of, Subject } from 'rxjs';
import { ToastrService } from 'ngx-toastr';
import { SipatService } from '../../../core/services/sipat.service';
import { SipatAdminCandidate, SipatAdminElection, SipatAvailability } from '../../../models/sipat.model';
import { SipatAdminComponent } from './sipat-admin.component';

describe('SipatAdminComponent candidate list', () => {
  let fixture: ComponentFixture<SipatAdminComponent>;
  let availability: Subject<SipatAvailability>;
  const candidate: SipatAdminCandidate = { id: 1, name: 'Candidato', position: 'Cargo', photoUrl: 'photo.png', voteCount: 0 };
  const election: SipatAdminElection = {
    id: 1, title: 'SIPAT 2026', startsAtUtc: '2026-12-22T13:00:00Z', endsAtUtc: '2026-12-22T14:00:00Z',
    status: 'scheduled', candidateCount: 1, voteCount: 0
  };
  const saveCandidate = vi.fn();
  const deleteCandidate = vi.fn();

  beforeEach(() => {
    availability = new Subject<SipatAvailability>();
    saveCandidate.mockClear();
    deleteCandidate.mockClear();
    TestBed.configureTestingModule({ imports: [SipatAdminComponent, RouterTestingModule], providers: [
      { provide: SipatService, useValue: {
        availability$: availability, getAdminElections: () => of([election]), getAdminCandidates: () => of([candidate]),
        photoUrl: (path: string) => path, save: saveCandidate, delete: deleteCandidate
      } },
      { provide: ToastrService, useValue: { error: vi.fn(), success: vi.fn() } }
    ] });
    fixture = TestBed.createComponent(SipatAdminComponent);
    fixture.detectChanges();
    fixture.componentInstance.openElection(election);
    fixture.detectChanges();
  });

  it.each(['open', 'closed'] as const)('disables add and remove with zero votes when the election is %s', async status => {
    const component = fixture.componentInstance;
    expect(component.canManageCandidates).toBe(true);
    component.selectedElection = { ...election, status };
    fixture.detectChanges();
    const buttons = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>);
    expect(buttons.find(button => button.textContent?.includes('Novo candidato'))?.disabled).toBe(true);
    expect(buttons.find(button => button.getAttribute('aria-label') === 'Excluir Candidato')?.disabled).toBe(true);
    expect(buttons.find(button => button.getAttribute('aria-label') === 'Editar Candidato')?.disabled).toBe(false);
    component.edit();
    expect(component.showForm).toBe(false);
    await component.remove(candidate);
    expect(deleteCandidate).not.toHaveBeenCalled();
    component.edit(candidate);
    expect(component.showForm).toBe(true);
  });

  it('blocks an unfinished new candidate form as soon as the election opens', () => {
    const component = fixture.componentInstance;
    component.edit();
    component.name = 'Novo candidato';
    component.position = 'Cargo';
    component.photo = new File(['image'], 'photo.png');
    availability.next({ election, serverTime: election.startsAtUtc, nextChangeAt: election.endsAtUtc });
    fixture.detectChanges();
    component.save({ invalid: false } as NgForm);
    expect(saveCandidate).not.toHaveBeenCalled();
    expect(component.canManageCandidates).toBe(false);
    expect(fixture.nativeElement.querySelector('button[type="submit"]').disabled).toBe(true);
  });
});
