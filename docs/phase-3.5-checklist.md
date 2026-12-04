# Checklist de la phase 3.5 — Meetings récurrents

Référence produit : [PROJET.md](../PROJET.md) §5.3, §6, §7, §8, §9 (R6–R8, R15, R18, R27).

Stack figée : **ASP.NET Core Web API + React + SQLite**.  
Coche au fur et à mesure. Le code n’est fourni que sur demande.

**Prérequis :** phase 3 (meetings simples, conflits, libre / occupé, grille horaire enrichie).

## Préparation

- [ ] Relire le périmètre de la phase 3.5 dans `PROJET.md` (inclus / exclu)
- [ ] Comprendre le principe : on stocke la **règle** et les **exceptions**, jamais une copie de chaque occurrence
- [ ] Lire la notion de `RRULE` (RFC 5545) : on en implémente un sous-ensemble (`FREQ`, `INTERVAL`, `BYDAY`, `UNTIL`, `COUNT`)
- [x] Figer le cas du « 31 du mois » en récurrence mensuelle (mois sans 31 : occurrence sautée ou dernier jour du mois)
- [x] Figer l’horizon de vérification des conflits pour une série sans fin (ex. 12 mois)

## Backend (API)

- [x] 1. Modèles `MeetingSeries`, `MeetingSeriesParticipant`, `MeetingOccurrenceException` (+ migration)
- [x] 2. Service d’**expansion** : occurrences d’une série sur `[from, to]`, exceptions appliquées
  - [x] Calcul en heure locale du fuseau de l’organisateur, puis conversion en UTC (10h reste 10h après un changement d’heure)
  - [x] Quotidienne, hebdomadaire (jours choisis), mensuelle ; intervalle ; fin par date ou par nombre
- [x] 3. Créer une série
  - [x] Validation : au moins une occurrence, intervalle ≥ 1, jours choisis pour une hebdomadaire
  - [x] R6–R8 et horaire effectif vérifiés sur chaque occurrence de l’horizon ; occurrences en conflit listées dans la réponse
- [x] 4. Modifier / annuler **cette occurrence** (exception)
- [x] 5. Modifier / annuler **cette occurrence et les suivantes** (la série est coupée en deux)
- [x] 6. Modifier / annuler **toute la série** (exceptions : voir les décisions ci-dessous)
- [ ] 7. Endpoint calendrier et libre / occupé : occurrences incluses, mélangées aux meetings simples
- [ ] 8. Notifications : participants avertis d’une série créée, modifiée ou annulée
- [ ] 9. Autorisation : organisateur ou Admin pour modifier ; participants en lecture
- [ ] 9b. Endpoint **Trouver un créneau** (R27) : participants + durée → 3 premiers créneaux sur 14 jours
  - [ ] Tranches de 15 min, jamais dans le passé, dans l’horaire effectif de chacun (son fuseau)
  - [ ] Exclut congés, absences, meetings, occurrences et blocs fermes ; bloc souple ignoré seulement pour un meeting d’équipe
  - [ ] Sans résultat : indiquer qui bloque le plus (« sans Sam : 4 créneaux »)
  - [ ] Série récurrente : créneau libre sur les 4 premières occurrences

## Frontend (React)

- [ ] 10. Écran **Créer un meeting** : option « Répéter » (fréquence, intervalle, jours, fin)
  - [ ] Aperçu en clair : « Toutes les 2 semaines le lundi et le mercredi à 10h, jusqu’au 31 déc. »
  - [ ] Liste des occurrences en conflit avant d’enregistrer
- [ ] 11. Icône de récurrence sur les occurrences (grille horaire et vue mois)
- [ ] 12. Boîte de dialogue au moment de modifier ou d’annuler : **Cette occurrence / Les suivantes / Toutes**
- [ ] 13. Détail d’une occurrence : règle de la série affichée, lien vers la série
- [ ] 14. Bouton **Trouver un créneau** dans l’écran de création : 3 propositions dans le fuseau de l’organisateur ; un clic remplit date et heures

## Fin de phase — Lieu du meeting

- [ ] 15. Champ **`Location`** (texte libre, optionnel, longueur max) sur le meeting simple, la série et l’exception d’occurrence (+ migration)
  - [ ] Une exception peut changer le lieu d’une seule occurrence, comme le titre ou l’heure
  - [ ] Validation côté API : si le texte ressemble à un lien, seuls `http://` et `https://` sont acceptés (jamais `javascript:`)
- [ ] 16. Écran de création / édition : input **Lieu** avec placeholder « Salle, adresse ou lien de visio (Teams, Zoom…) »
- [ ] 17. Détail du meeting (et de l’occurrence) : affichage du lieu
  - [ ] Lien `http(s)` → lien cliquable « Rejoindre » (nouvel onglet, `rel="noopener noreferrer"`)
  - [ ] Autre texte → texte simple + petite icône 📍 vers Google Maps (recherche du texte), sans transformer le texte lui-même en lien

## Validation manuelle

- [ ] Réunion chaque lundi à 10h visible toutes les semaines, sans saisie répétée
- [ ] Une occurrence déplacée au mardi n’affecte pas les autres lundis
- [ ] « Cette occurrence et les suivantes » : les occurrences passées restent inchangées
- [ ] Une occurrence qui tombe sur un congé approuvé d’un participant est signalée
- [ ] 10h reste 10h avant et après le passage à l’heure normale (novembre)
- [ ] Une série « 10 occurrences » s’arrête bien après la 10e
- [ ] Mensuelle le 31 : comportement conforme à la règle figée
- [ ] Trouver un créneau avec un collègue de Paris : les propositions tombent dans les heures de travail des deux sites
- [ ] Personne de libre sur 14 jours : message qui nomme la personne qui bloque le plus
- [ ] Lieu « https://teams.microsoft.com/… » : lien « Rejoindre » qui ouvre un nouvel onglet
- [ ] Lieu « 1000 rue Sherbrooke O, Montréal » : texte + icône 📍 qui ouvre Google Maps
- [ ] Lieu « javascript:alert(1) » : refusé par l’API
- [ ] Lieu changé sur une seule occurrence : les autres gardent le lieu de la série

## Bonus

- [ ] Mensuelle « le 2e mardi du mois »
- [ ] Tests API : expansion (changement d’heure, fin par nombre, exceptions), découpe d’une série

## Notes / blocages

_(À remplir au fil de l’eau)_

- Décisions (2026-11-30) :
  - Mensuelle le 29, 30 ou 31 : les mois qui n’ont pas ce jour, l’occurrence tombe le **dernier jour du mois** ; l’aperçu le dit (« le 31, ou le dernier jour du mois »)
  - Horizon de vérification des conflits : **12 mois** (série sans fin ou plus longue)
  - « Toute la série » : les **annulations** restent toujours ; les occurrences **déplacées** restent si seuls le titre, la description ou les participants changent ; si la règle ou l’heure change, elles reprennent l’horaire de la série (avertissement avant d’enregistrer)
  - Les **blocs personnels** peuvent aussi être récurrents (même mécanique, sans participants ni notifications)
- À faire à l’étape 7 (2026-12-01) : `LoadOverlapsAsync` ne lit encore que les meetings simples. Lui faire lire aussi les séries des personnes (occurrences calculées sur la fenêtre) ; création de série, occurrence modifiée et meeting simple en profiteront tous. Prévoir d’**exclure l’occurrence modifiée** elle-même (équivalent de `excludeMeetingId` : série + `OriginalStartLocal`)
- Décisions (2026-12-01), série **déjà commencée** :
  - « Annuler toute la série » : le passé reste ; on coupe à la prochaine occurrence à venir. Pas encore commencée : supprimée
  - « Modifier toute la série » : titre ou description seulement → sur place, passé compris (corriger une faute) ; heure, règle ou **participants** → coupée à la prochaine occurrence à venir (le passé garde son heure et ses participants). Pas encore commencée : modifiée sur place
- Ajout (2026-12-02) : champ **Lieu** en fin de phase (étapes 15 à 17). « Lieu » (texte ou lien) reste distinct de la **salle réservée** de la phase 4 : un meeting hybride a les deux, le détail affiche les deux. Le lien Maps devient surtout utile en phase 4, quand les lieux internes passeront par le choix de salle et que le texte libre servira aux adresses externes
- À trancher à l’étape 15 : changer le lieu de « toute la série » déjà commencée → sur place comme le titre (corriger une adresse), ou coupée comme l’heure (le passé garde l’ancien lieu) ? Recommandation : **coupée**, un déménagement est un vrai changement
