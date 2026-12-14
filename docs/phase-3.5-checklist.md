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
- [x] 7. Endpoint calendrier et libre / occupé : occurrences incluses, mélangées aux meetings simples
- [x] 8. Notifications : participants avertis d’une série créée, modifiée ou annulée ; réponse à une série (accepter / décliner)
- [x] 9. Autorisation : organisateur ou Admin pour modifier ; participants en lecture (détail `GET` et couleur par participant)
- [x] 9b. Endpoint **Trouver un créneau** (R27) : participants + durée → 3 premiers créneaux sur 14 jours
  - [x] Tranches de 15 min, jamais dans le passé, dans l’horaire effectif de chacun (son fuseau)
  - [x] Exclut congés, absences, meetings, occurrences et blocs fermes ; bloc souple ignoré seulement pour un meeting d’équipe
  - [x] Sans résultat : indiquer qui bloque le plus (« sans Sam : 4 créneaux »)
  - [x] Série récurrente : créneau libre sur les 4 premières occurrences

## Frontend (React)

- [x] 10. Écran **Créer un meeting** : option « Répéter » (fréquence, intervalle, jours, fin)
  - [x] Aperçu en clair : « Toutes les 2 semaines le lundi et le mercredi à 10h, jusqu’au 31 déc. »
  - [x] Liste des occurrences en conflit avant d’enregistrer
- [x] 11. Icône de récurrence sur les occurrences (grille horaire et vue mois)
- [x] 12. Boîte de dialogue au moment de modifier ou d’annuler : **Cette occurrence / Les suivantes / Toutes**
- [x] 13. Détail d’une occurrence : règle de la série affichée, lien vers la série
- [x] 14. Bouton **Trouver un créneau** dans l’écran de création : 3 propositions dans le fuseau de l’organisateur ; un clic remplit date et heures

## Fin de phase — Lieu du meeting

- [x] 15. Champ **`Location`** (texte libre, optionnel, longueur max) sur le meeting simple, la série et l’exception d’occurrence (+ migration)
  - [x] Une exception peut changer le lieu d’une seule occurrence, comme le titre ou l’heure
  - [x] Validation côté API : si le texte ressemble à un lien, seuls `http://` et `https://` sont acceptés (jamais `javascript:`)
- [x] 16. Écran de création / édition : input **Lieu** avec placeholder « Salle, adresse ou lien de visio (Teams, Zoom…) »
- [x] 17. Détail du meeting (et de l’occurrence) : affichage du lieu
  - [x] Lien `http(s)` → lien cliquable « Rejoindre » (nouvel onglet, `rel="noopener noreferrer"`)
  - [x] Autre texte → texte simple + petite icône 📍 vers Google Maps (recherche du texte), sans transformer le texte lui-même en lien

## Validation manuelle

- [x] Réunion chaque lundi à 10h visible toutes les semaines, sans saisie répétée
- [x] Une occurrence déplacée au mardi n’affecte pas les autres lundis
- [x] « Cette occurrence et les suivantes » : les occurrences passées restent inchangées
- [x] Une occurrence qui tombe sur un congé approuvé d’un participant est signalée
- [x] 10h reste 10h avant et après le passage à l’heure normale (novembre)
- [x] Une série « 10 occurrences » s’arrête bien après la 10e
- [x] Mensuelle le 31 : comportement conforme à la règle figée
- [x] Trouver un créneau avec un collègue de Paris : les propositions tombent dans les heures de travail des deux sites
- [x] Personne de libre sur 14 jours : message qui nomme la personne qui bloque le plus
- [x] Lieu « https://teams.microsoft.com/… » : lien « Rejoindre » qui ouvre un nouvel onglet
- [x] Lieu « 1000 rue Sherbrooke O, Montréal » : texte + icône 📍 qui ouvre Google Maps
- [x] Lieu « javascript:alert(1) » : refusé par l’API
- [x] Lieu changé sur une seule occurrence : les autres gardent le lieu de la série

## Bonus

- [ ] Mensuelle « le 2e mardi du mois » → **reporté à la phase 2.6** (2026-12-14), avec le calcul « n-ième jour du mois » des fériés
- [x] Tests API : expansion (changement d’heure, fin par nombre, exceptions), découpe d’une série

## Notes / blocages

_(À remplir au fil de l’eau)_

- Décisions (2026-11-30) :
  - Mensuelle le 29, 30 ou 31 : les mois qui n’ont pas ce jour, l’occurrence tombe le **dernier jour du mois** ; l’aperçu le dit (« le 31, ou le dernier jour du mois »)
  - Horizon de vérification des conflits : **12 mois** (série sans fin ou plus longue)
  - « Toute la série » : les **annulations** restent toujours ; les occurrences **déplacées** restent si seuls le titre, la description ou les participants changent ; si la règle ou l’heure change, elles reprennent l’horaire de la série (avertissement avant d’enregistrer)
  - Les **blocs personnels** peuvent aussi être récurrents (même mécanique, sans participants ni notifications)
- Décisions « Trouver un créneau » (2026-12-06) :
  - Les 3 propositions tombent sur **3 jours différents** (jours du fuseau de l’organisateur) : le premier créneau libre de chacun des 3 premiers jours qui en ont un
  - Une personne **sans horaire défini** compte comme disponible de **8 h à 17 h, du lundi au vendredi**, dans son fuseau (fériés, congés et meetings toujours exclus)
  - Sans résultat, « qui bloque le plus » se compte dans la même unité : le nombre de jours qui auraient une proposition sans cette personne (« sans Sam : 4 jours possibles »)
- Fait à l’étape 7 (2026-12-04) : `LoadOverlapsAsync` lit aussi les occurrences (service `SeriesOccurrences`), avec exclusion de la série ou de l’occurrence modifiée. Étape 8 (2026-12-05) : avis de priorité et `AbsenceNotifier` voient aussi les occurrences
- Décisions (2026-12-01), série **déjà commencée** :
  - « Annuler toute la série » : le passé reste ; on coupe à la prochaine occurrence à venir. Pas encore commencée : supprimée
  - « Modifier toute la série » : titre ou description seulement → sur place, passé compris (corriger une faute) ; heure, règle ou **participants** → coupée à la prochaine occurrence à venir (le passé garde son heure et ses participants). Pas encore commencée : modifiée sur place
- Ajout (2026-12-02) : champ **Lieu** en fin de phase (étapes 15 à 17). « Lieu » (texte ou lien) reste distinct de la **salle réservée** de la phase 4 : un meeting hybride a les deux, le détail affiche les deux. Le lien Maps devient surtout utile en phase 4, quand les lieux internes passeront par le choix de salle et que le texte libre servira aux adresses externes
- Décisions Lieu (2026-12-10) :
  - Changer le lieu de « toute la série » déjà commencée → **coupée** à la prochaine occurrence, comme l’heure (le passé garde l’ancien lieu) ; pas encore commencée : sur place
  - Validation : tout texte qui commence par un schéma (« mot: » collé, ex. `javascript:`, `data:`, `file:`) est refusé, sauf `http://` et `https://` (lien absolu valide) ; « Salle : B204 » passe
  - Longueur maximale : **500** caractères (liens Teams avec paramètres)
- Décision (2026-12-10) : « Cette occurrence » ne change que le **titre, la description et l’heure** (et le lieu à l’étape 15) ; les **participants** restent ceux de la série. Participants propres à une occurrence : idée pour plus tard (table par exception, conflits, libre / occupé, notifications, réponses)
