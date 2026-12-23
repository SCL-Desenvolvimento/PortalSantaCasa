import { NgModule } from '@angular/core';
import { RouterModule, Routes } from '@angular/router';

import { HomeComponent } from './pages/home/home.component';
import { DocumentsViewComponent } from './pages/documents-view/documents-view.component';
import { NewsDetailComponent } from './pages/news-detail/news-detail.component';
import { NewsViewComponent } from './pages/news-view/news-view.component';
import { InternalAnnouncementViewComponent } from './pages/internal-announcement-view/internal-announcement-view.component';
import { InternalAnnouncementDetailComponent } from './pages/internal-announcement-detail/internal-announcement-detail.component';

import { PublicLayoutComponent } from './layout/public-layout/public-layout.component';
import { AdminLayoutComponent } from './admin/layout/admin-layout/admin-layout.component';
import { AuthGuard } from './core/guards/auth.guard';
import { RoleGuard } from './core/guards/role.guard';
import { FormsComponent } from './pages/forms/forms.component';
import { EventDetailComponent } from './pages/event-detail/event-detail.component';
import { BenefitsComponent } from './pages/benefits/benefits.component';
import { CipaVotingComponent } from './pages/cipa-voting/cipa-voting.component';

const routes: Routes = [
  {
    path: '',
    component: PublicLayoutComponent,
    children: [
      { path: '', component: HomeComponent },
      { path: 'documentos', component: DocumentsViewComponent },
      { path: 'noticias', component: NewsViewComponent },
      { path: 'noticia/:id', component: NewsDetailComponent },
      { path: 'comunicados', component: InternalAnnouncementViewComponent },
      { path: 'comunicado/:id', component: InternalAnnouncementDetailComponent },
      { path: 'evento/:id', component: EventDetailComponent },
      { path: 'formularios', component: FormsComponent },
      { path: 'beneficios', component: BenefitsComponent },
      { path: 'cipa', component: CipaVotingComponent },
      { path: 'sipat', redirectTo: 'cipa', pathMatch: 'full' },
      {
        path: 'games',
        loadChildren: () => import('./pages/games/games.module').then(m => m.GamesModule)
      }
    ]
  },
  {
    path: 'admin',
    component: AdminLayoutComponent,
    canActivate: [AuthGuard, RoleGuard],
    data: {
      roles: ['admin', 'editor', 'viewer']
    },
    children: [
      {
        path: '',
        loadChildren: () => import('./admin/admin.module').then(m => m.AdminModule)
      }
    ]
  }
];

@NgModule({
  imports: [RouterModule.forRoot(routes)],
  exports: [RouterModule]
})
export class AppRoutingModule { }
