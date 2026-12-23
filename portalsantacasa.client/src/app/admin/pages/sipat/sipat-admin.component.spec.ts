import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NgForm } from '@angular/forms';
import { RouterTestingModule } from '@angular/router/testing';
import { of, Subject } from 'rxjs';
import { ToastrService } from 'ngx-toastr';
import Swal from 'sweetalert2/dist/sweetalert2.esm.all.js';
import { AuthService } from '../../../core/services/auth.service';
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
  const deleteElection = vi.fn();
  const refreshAvailability = vi.fn();
  let role: string;
  let elections: SipatAdminElection[];

  beforeEach(() => {
    availability = new Subject<SipatAvailability>();
    saveCandidate.mockClear();
    deleteCandidate.mockClear();
    deleteElection.mockReset();
    refreshAvailability.mockClear();
    role = 'admin';
    elections = [election];
    TestBed.configureTestingModule({ imports: [SipatAdminComponent, RouterTestingModule], providers: [
      { provide: SipatService, useValue: {
        availability$: availability, getAdminElections: () => of(elections), getAdminCandidates: () => of([candidate]),
        photoUrl: (path: string) => path, save: saveCandidate, delete: deleteCandidate, deleteElection, refreshAvailability
      } },
      { provide: AuthService, useValue: { getUserInfo: () => role } },
      { provide: ToastrService, useValue: { error: vi.fn(), success: vi.fn() } }
    ] });
    fixture = TestBed.createComponent(SipatAdminComponent);
    fixture.detectChanges();
    fixture.componentInstance.openElection(election);
    fixture.detectChanges();
  });

  afterEach(() => vi.restoreAllMocks());

  it('hides election deletion from regular administrators and blocks direct invocation', async () => {
    const component = fixture.componentInstance;
    component.backToElections();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[aria-label="Excluir votação SIPAT 2026"]')).toBeNull();
    const confirmation = vi.spyOn(Swal, 'fire');
    await component.removeElection(election);
    expect(confirmation).not.toHaveBeenCalled();
    expect(deleteElection).not.toHaveBeenCalled();
  });

  it.each(['scheduled', 'open', 'closed'] as const)('permits a superadmin to remove a %s election after confirmation', async status => {
    role = 'SuperAdmin';
    const target = { ...election, status, voteCount: status === 'scheduled' ? 0 : 3 };
    const other = { ...election, id: 2, title: 'SIPAT 2027' };
    elections = [target, other];
    const component = fixture.componentInstance;
    component.backToElections();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[aria-label="Excluir votação SIPAT 2026"]')).not.toBeNull();
    const confirmation = vi.spyOn(Swal, 'fire').mockResolvedValue({ isConfirmed: false, isDenied: false, isDismissed: true });
    await component.removeElection(target);
    expect(deleteElection).not.toHaveBeenCalled();

    confirmation.mockResolvedValue({ isConfirmed: true, isDenied: false, isDismissed: false });
    deleteElection.mockImplementation(() => {
      elections = [other];
      return of(undefined);
    });
    await component.removeElection(target);
    expect(deleteElection).toHaveBeenCalledExactlyOnceWith(1);
    expect(refreshAvailability).toHaveBeenCalledOnce();
    expect(component.elections).toEqual([other]);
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
