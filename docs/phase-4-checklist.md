# Checklist de la phase 4 — Ressources réservables (salles, équipements, véhicules…)

Référence produit : [PROJET.md](../PROJET.md) §5.4, §6, §7, §8, §9 (R8).

Stack figée : **ASP.NET Core Web API + React + SQLite**.  
Coche au fur et à mesure. Le code n’est fourni que sur demande.

**Prérequis :** phase 3 (meetings) — réservations souvent liées à un meeting ; réservation seule possible. Phase 2 (approbations) pour la longue durée.

## Préparation

- [ ] Relire le périmètre de la phase 4 dans `PROJET.md`
- [ ] Figer : `ResourceCategory`, `Resource`, `ResourceReservation`, `ResourceOutage`
- [ ] **Un seul modèle `Resource`** pour tout (salles, projecteurs, véhicules…), rangé dans une **catégorie** créée par l’admin
- [ ] Ressources **rattachées à un site** : un Admin gère celles de son site, l’Admin global toutes (comme R23)
- [ ] Une catégorie porte :
  - [ ] son **mode de réservation** : **à l’heure** (peut être liée à un meeting) ou **à la journée** (toujours une réservation seule)
  - [ ] **substituable** oui / non : deux projecteurs sont interchangeables, deux salles non
  - [ ] **approbation requise** oui / non (ex. véhicule)
- [ ] Clarifier : réservation **liée au meeting** vs **réservation seule**
- [ ] Règle R8 : ressource libre sur **tout** l’intervalle `[début, fin]`, sinon refus clair

## Backend (API)

- [ ] 1. Modèles `ResourceCategory` + `Resource` (site, actif / inactif) + migration
- [ ] 2. Modèle `ResourceReservation` (+ migration, lien `MeetingId?`)
- [ ] 3. Seed : catégories (Salle, Projecteur, Portable de prêt, Véhicule) + quelques ressources sur deux sites
- [ ] 4. Admin : CRUD catégories et ressources (actif / inactif)
  - [ ] **Historique** par ressource (dépannage) : table `ResourceEvent` en ajout seulement, jamais modifiée
    - [ ] Événements : réservée, modifiée, annulée, substituée (de / vers), retirée d’un meeting, indisponibilité déclarée / levée, prise, rendue (en retard ou non), activée / désactivée
    - [ ] Chaque ligne : date, qui a agi (ou « Système » pour une substitution automatique), réservant, période réservée, meeting lié s’il y en a un
    - [ ] Conservé un temps limité, puis purgé automatiquement (durée à trancher)
    - [ ] Visible par l’Admin du site de la ressource, l’Admin global pour tous les sites ; jamais par un employé
- [ ] 5. Algorithme de disponibilité sur `[StartAt, EndAt]` (pas de chevauchement)
- [ ] 6. Réserver une ressource à l’heure (avec ou sans meeting)
- [ ] 7. Création / update de meeting avec ressource requise → refus si prise (R8)
- [ ] 8. Annulation meeting / réservation → **libération** de la ressource
- [ ] 9. Endpoint « ressources disponibles » pour un créneau donné
- [ ] 10. **Indisponibilité temporaire** : modèle `ResourceOutage` (ressource, début, fin optionnelle, raison : travaux, défectueux…) + migration
  - [ ] Distinct de **inactif** (retiré du catalogue pour de bon)
  - [ ] L’algorithme de disponibilité traite une indisponibilité comme une réservation qui bloque le créneau
  - [ ] Seul l’Admin la déclare en phase 4 (l’Agent IT en phase 5, via un ticket)
- [ ] 11. Réservations déjà faites sur la période d’indisponibilité
  - [ ] Catégorie **substituable** : substitution automatique par une ressource de la **même catégorie**, même site, active et libre sur tout l’intervalle (R8) ; **aucune notification**, le détail montre simplement la nouvelle ressource
  - [ ] Sans substitut, ou catégorie **non substituable** (salle) : ressource retirée de la réservation, réservant / organisateur notifié avec les ressources libres de la même catégorie sur ce créneau
  - [ ] Jamais d’annulation automatique du meeting
- [ ] 12. **Ce qui est offert** : l’API renvoie, pour le site de l’utilisateur, les catégories qui ont au moins une ressource active (avec `/me` ou un petit endpoint)
  - [ ] Une catégorie dont toutes les ressources sont en indisponibilité reste offerte (« aucune disponible »), elle n’est pas cachée

### Longue durée (catégories « à la journée »)

- [ ] 13. Réservation en **jours** (ou demi-journées), toujours seule (jamais liée à un meeting)
- [ ] 14. **Approbation** par le gestionnaire si la catégorie l’exige (réutiliser la mécanique des congés, phase 2)
- [ ] 15. **Prise et retour** : statuts `Réservée` → `Prise` → `Rendue` ; date de retour réelle enregistrée
- [ ] 16. **Retour en retard** : ressource non rendue à la fin → prochain réservant et admin notifiés ; la réservation suivante est signalée en danger
- [ ] 17. Avertissement si la réservation tombe pendant un **congé approuvé** du réservant

## Frontend (React)

- [ ] 18. Écran Admin **Catalogue** : une `<section>` par catégorie (plus la gestion des catégories)
  - [ ] Ajouter, modifier, désactiver ; déclarer / lever une indisponibilité (raison, période)
  - [ ] Toujours visible pour l’admin, même catalogue vide (sinon impossible d’ajouter la première ressource)
  - [ ] Historique d’une ressource : liste chronologique (plus récent en haut), filtre par période ; lien vers le meeting concerné
- [ ] 19. À la création / édition de meeting : sélection ressource (catégories à l’heure) + feedback indispo
- [ ] 20. Écran **Réserver** (réservation seule) : à l’heure ou à la journée selon la catégorie
- [ ] 21. Écran **Mes réservations** (à venir, en cours, passées) ; prise et retour pour la longue durée
- [ ] 22. Affichage sur le calendrier / détail meeting : ressources associées
  - [ ] Salle réservée affichée **à côté** du champ Lieu (phase 3.5), pas à sa place
- [ ] 23. **Masquer ce qui n’existe pas** (d’après l’étape 12) :
  - [ ] Aucune catégorie offerte sur le site → onglet **Réserver** caché dans la sidebar
  - [ ] Aucune catégorie à l’heure → sélecteur de ressources caché dans le formulaire de meeting
  - [ ] **Mes réservations** reste visible tant que l’utilisateur a une réservation, même si la ressource a été désactivée depuis

## Validation manuelle

- [ ] Double booking impossible sur la même ressource
- [ ] Meeting avec salle requise refusé si salle prise
- [ ] Idem équipements
- [ ] Libération de ressource si annulation
- [ ] Ressource inactive non réservable
- [ ] Message d’erreur clair côté UI
- [ ] Projecteur A déclaré défectueux, projecteur B libre : le meeting affiche B, personne n’est notifié
- [ ] Seul projecteur du site défectueux : retiré du meeting, organisateur notifié
- [ ] Salle en travaux : meeting gardé sans salle, organisateur notifié avec les salles libres
- [ ] Salle en indisponibilité non proposée sur ce créneau, proposée après la fin
- [ ] Véhicule réservé du lundi au mercredi : impossible de le réserver le mardi
- [ ] Véhicule avec approbation : réservation en attente tant que le gestionnaire n’a pas approuvé
- [ ] Véhicule non rendu le mercredi soir : le réservant du jeudi et l’admin sont notifiés
- [ ] Site sans aucune ressource : pas d’onglet Réserver, pas de sélecteur dans le meeting ; l’admin voit quand même le Catalogue
- [ ] Les deux projecteurs en réparation : le sélecteur reste visible avec « aucun disponible »
- [ ] Projecteur A défectueux, meeting basculé sur B : l’historique de A et de B montre la substitution, faite par « Système »
- [ ] Réservation annulée : elle reste visible dans l’historique avec qui l’a annulée
- [ ] Un employé n’a pas accès à l’historique ; un Admin de Montréal ne voit pas celui de Paris

## Bonus

- [ ] Capacité salle vs nombre de participants
- [ ] Longue durée : permis de conduire au dossier, kilométrage et état constatés au retour
- [ ] Tests API (chevauchements, libération, substitution, retour en retard)

## Notes / blocages

_(À remplir au fil de l’eau)_

- Idées (2026-12-02) : indisponibilité temporaire, substitution automatique, ressources par site, modèle unifié `Resource` + catégories, réservation longue durée, masquage de ce qui n’est pas offert
- Exemples de catégories : salle, projecteur, caméra / kit vidéo, portable de prêt, cellulaire de garde, kit de démo / stand de salon, outillage, véhicule de service, remorque, place de stationnement, poste en bureau partagé, casier
- À trancher : ressource réservée sur une **série** (phase 3.5) — la substitution se fait occurrence par occurrence (exception), ou sur toute la série si l’indisponibilité couvre tout ?
- À trancher : durée de conservation de l’historique (recommandation : **90 jours**, assez pour retrouver « qui avait la remorque le mois passé » sans garder un journal de tout le monde indéfiniment)
- À trancher : une place de stationnement ou un poste partagé, c’est « à la journée » sans prise ni retour — un 3e mode, ou prise / retour optionnels par catégorie ?
