import { beforeEach, describe, expect, it, vi } from "vitest";
import { ComponentTestModule } from '../../../../testing/component-test.module';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { MenuService } from '../../../core/services/menu.service';

import { MenuComponent } from './menu.component';

describe('MenuComponent', () => {
    let component: MenuComponent;
    let fixture: ComponentFixture<MenuComponent>;

    beforeEach(async () => {
        await TestBed.configureTestingModule({
            imports: [ComponentTestModule],
            declarations: [MenuComponent]
        })
            .compileComponents();

        fixture = TestBed.createComponent(MenuComponent);
        component = fixture.componentInstance;
        fixture.detectChanges();
    });

    it('should create', () => {
        expect(component).toBeTruthy();
    });

    it('defaults to an all-day menu and submits the selected dinner period', async () => {
        const create = vi.spyOn(TestBed.inject(MenuService), 'createMenu').mockReturnValue(of({}));
        component.openMenuFormForDay('Segunda');
        fixture.detectChanges();
        await fixture.whenStable();

        const period: HTMLSelectElement = fixture.nativeElement.querySelector('#menuPeriodo');
        expect(Array.from(period.options, option => option.text)).toEqual(['Dia todo', 'Almoço', 'Jantar']);
        expect(period.value).toBe('DiaTodo');
        period.value = 'Janta';
        period.dispatchEvent(new Event('change'));
        component.menuFormData.titulo = 'Janta';
        component.menuFormData.descricao = 'Cardápio da noite';
        component.imageFile = new File(['imagem'], 'janta.png', { type: 'image/png' });
        component.saveMenu();

        const body = create.mock.calls[0][0];
        expect(body.get('periodo')).toBe('Janta');
        expect(body.get('diaDaSemana')).toBe('Segunda');
    });
});
