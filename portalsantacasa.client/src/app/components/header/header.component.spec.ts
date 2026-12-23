import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ComponentTestModule } from '../../../testing/component-test.module';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { SipatService } from '../../core/services/sipat.service';
import { SipatAvailability } from '../../models/sipat.model';

import { HeaderComponent } from './header.component';

describe('HeaderComponent', () => {
    let component: HeaderComponent;
    let fixture: ComponentFixture<HeaderComponent>;
    let availability: BehaviorSubject<SipatAvailability | null>;

    beforeEach(async () => {
        availability = new BehaviorSubject<SipatAvailability | null>(null);
        await TestBed.configureTestingModule({
            imports: [ComponentTestModule],
            declarations: [HeaderComponent],
            providers: [{ provide: SipatService, useValue: { availability$: availability.asObservable() } }]
        })
            .compileComponents();

        fixture = TestBed.createComponent(HeaderComponent);
        component = fixture.componentInstance;
        fixture.detectChanges();
    });

    it('should create', () => {
        expect(component).toBeTruthy();
    });

    it('shows the SIPAT navigation only while an election is open', () => {
        const navItem = () => fixture.nativeElement.querySelector('a[href="/sipat"]');
        expect(navItem()).toBeNull();
        availability.next({ election: { id: 1, title: 'SIPAT 2026', startsAtUtc: '2026-12-22T13:00:00Z', endsAtUtc: '2026-12-22T14:00:00Z' }, serverTime: '2026-12-22T13:30:00Z', nextChangeAt: '2026-12-22T14:00:00Z' });
        fixture.detectChanges();
        expect(navItem()).not.toBeNull();
        availability.next({ election: null, serverTime: '2026-12-22T14:00:00Z', nextChangeAt: null });
        fixture.detectChanges();
        expect(navItem()).toBeNull();
    });

    afterEach(() => {
        component.closeMobileMenu();
        vi.unstubAllGlobals();
    });

    it.each([1024, 1300])('keeps the drawer open at %i px within the compact layout', (width) => {
        vi.stubGlobal('innerWidth', width);
        component.toggleMobileMenu();
        component.onResize(new Event('resize'));
        expect(component.mobileMenuOpen).toBe(true);
        expect(document.body.style.overflow).toBe('hidden');
    });

    it('closes the drawer and restores scrolling when returning to desktop', () => {
        vi.stubGlobal('innerWidth', 1440);
        component.toggleMobileMenu();
        component.onResize(new Event('resize'));
        expect(component.mobileMenuOpen).toBe(false);
        expect(document.body.style.overflow).toBe('');
    });

    it('closes the drawer after selecting a navigation destination', () => {
        vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
        component.toggleMobileMenu();
        fixture.detectChanges();
        fixture.nativeElement.querySelector('a[href="/comunicados"]').click();
        expect(component.mobileMenuOpen).toBe(false);
        expect(document.body.style.overflow).toBe('');
    });

    it('moves focus into the drawer and restores it after closing', async () => {
        component.toggleMobileMenu();
        fixture.detectChanges();
        await new Promise(resolve => setTimeout(resolve, 0));
        expect(document.activeElement).toBe(fixture.nativeElement.querySelector('.nav-close'));
        component.closeMobileMenu();
        expect(document.activeElement).toBe(fixture.nativeElement.querySelector('.mobile-menu-toggle'));
    });

    it('keeps Shift+Tab inside the open drawer', () => {
        component.toggleMobileMenu();
        fixture.detectChanges();
        fixture.nativeElement.querySelector('.nav-close').focus();
        const event = new KeyboardEvent('keydown', { key: 'Tab', shiftKey: true, cancelable: true });
        component.handleKeyboardShortcut(event);
        expect(event.defaultPrevented).toBe(true);
        expect(document.activeElement).toBe(fixture.nativeElement.querySelector('.btn-login-mobile'));
    });
});
