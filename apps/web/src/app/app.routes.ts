import { Routes } from '@angular/router';
import { CampaignSelectionPage } from './features/campaigns/pages/campaign-selection/campaign-selection.page';
import { ChatPage } from './features/chat/pages/chat/chat.page';
import { SourceInspectPage } from './features/sources/pages/source-inspect/source-inspect.page';
import { SourcesPage } from './features/sources/pages/sources/sources.page';
import { StatePage } from './features/state/pages/state/state.page';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'campaigns' },
  { path: 'campaigns', title: 'Campañas — Lorekeeper', component: CampaignSelectionPage },
  { path: 'campaigns/:campaignId/chat', title: 'Chat — Lorekeeper', component: ChatPage },
  {
    path: 'campaigns/:campaignId/chat/:threadId',
    title: 'Conversación — Lorekeeper',
    component: ChatPage,
  },
  {
    path: 'campaigns/:campaignId/sources',
    title: 'Fuentes — Lorekeeper',
    component: SourcesPage,
  },
  {
    path: 'campaigns/:campaignId/sources/:sourceId',
    title: 'Fuente — Lorekeeper',
    component: SourceInspectPage,
  },
  { path: 'campaigns/:campaignId/state', title: 'Estado — Lorekeeper', component: StatePage },
];
