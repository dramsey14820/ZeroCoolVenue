namespace ZeroCoolVenue.Shared.UI.Features.Localization;

public static class UiStringDefaults
{
    private static readonly Dictionary<string, string> EnglishStrings = new(StringComparer.Ordinal)
    {
        // Navigation & Chrome
        [UiStringKeys.NavPrimaryAria] = "Primary navigation",
        [UiStringKeys.NavAccountMenuAria] = "Account and utility menu",
        [UiStringKeys.NavAccount] = "Account",
        [UiStringKeys.NavToggleMenu] = "Toggle navigation",
        [UiStringKeys.NavMobileAria] = "Mobile navigation",
        [UiStringKeys.NavCloseMenu] = "Close navigation menu",
        [UiStringKeys.NavMobilePrimaryAria] = "Mobile primary navigation",
        [UiStringKeys.LangLabel] = "Language",
        [UiStringKeys.LangSelectAria] = "Select language",
        [UiStringKeys.LangAvailableAria] = "Available languages",
        [UiStringKeys.AccountSignOut] = "Sign Out",

        // Footer
        [UiStringKeys.FooterContactUs] = "Contact Us",
        [UiStringKeys.FooterAllRightsReserved] = "All rights reserved.",
        [UiStringKeys.FooterOpenInMapsFormat] = "Open {0} address in maps",

        // 404 Page Not Found
        [UiStringKeys.NotFoundEyebrow] = "404 · Page Not Found",
        [UiStringKeys.NotFoundHeading] = "We Couldn\u2019t Find That Page",
        [UiStringKeys.NotFoundMessage] = "The page you are looking for may have moved or is no longer available. Return to the venue storefront or sign in to your account.",
        [UiStringKeys.NotFoundReturnHome] = "Return to Home",
        [UiStringKeys.CommonSignIn] = "Sign In",

        // Shared Public Form Labels
        [UiStringKeys.FormFullName] = "Full Name",
        [UiStringKeys.FormEmail] = "Email Address",
        [UiStringKeys.FormPhone] = "Phone",
        [UiStringKeys.FormPhoneOptional] = "Phone (optional)",
        [UiStringKeys.FormEventType] = "Event Type",
        [UiStringKeys.FormEventDate] = "Event Date",
        [UiStringKeys.FormPreferredEventDate] = "Preferred Event Date",
        [UiStringKeys.FormPreferredEventDateOptional] = "Preferred Event Date (optional)",
        [UiStringKeys.FormGuestCount] = "Estimated Guest Count",
        [UiStringKeys.FormNotesOptional] = "Notes (optional)",
        [UiStringKeys.FormTellUsAboutEvent] = "Tell us about your event",
        [UiStringKeys.FormRequiredNote] = "* Required",

        // Book a Tour
        [UiStringKeys.TourEyebrow] = "Book a Tour",
        [UiStringKeys.TourHeroHeading] = "Choose a venue walkthrough that fits your schedule.",
        [UiStringKeys.TourHeroLead] = "Available tour times are checked live against our venue calendar so you can choose a date and time for your private walkthrough.",
        [UiStringKeys.TourConfirmedHeading] = "Private Tour Confirmed",
        [UiStringKeys.TourDateLabel] = "Tour Date",
        [UiStringKeys.TourSlotAvailable] = "Available",
        [UiStringKeys.TourSlotSelected] = "Selected",
        [UiStringKeys.TourSlotBooked] = "Booked",
        [UiStringKeys.TourSlotNoticeRequired] = "Notice Required",
        [UiStringKeys.TourReserveHeading] = "2. Reserve Your Appointment",
        [UiStringKeys.TourSubmitBtn] = "Confirm Private Tour",

        // Availability
        [UiStringKeys.AvailabilityEyebrow] = "Event Date Checker",
        [UiStringKeys.AvailabilityHeading] = "Check Event Date Availability",
        [UiStringKeys.AvailabilityLead] = "Select your target celebration date to see real-time availability, explore nearby open dates, or send an inquiry to our venue team.",
        [UiStringKeys.AvailabilityStepCheck] = "1. Check Your Date",
        [UiStringKeys.AvailabilityTargetDate] = "Target Event Date",
        [UiStringKeys.AvailabilityCheckBtn] = "Check Availability",
        [UiStringKeys.AvailabilityBookTourBtn] = "Book a Private Tour",
        [UiStringKeys.AvailabilityCreateAccountBtn] = "Create Customer Account",
        [UiStringKeys.AvailabilityNearbyDates] = "Nearby Available Dates:",
        [UiStringKeys.AvailabilityStepInquiry] = "2. Submit an Event Inquiry",
        [UiStringKeys.AvailabilitySendRequestBtn] = "Send Venue Request",
        [UiStringKeys.AvailabilityInquiryReceived] = "Inquiry Received!",

        // Payment
        [UiStringKeys.PaymentEyebrow] = "Venue Payment",
        [UiStringKeys.PaymentHeading] = "Simple, secure payment for your event booking.",
        [UiStringKeys.PaymentLead] = "Choose a deposit or make a balance payment with a clear live summary before checkout.",
        [UiStringKeys.PaymentChoiceEyebrow] = "Payment Choice",
        [UiStringKeys.PaymentChoiceDeposit] = "Deposit",
        [UiStringKeys.PaymentChoiceBalance] = "Remaining Balance",
        [UiStringKeys.PaymentDetailsEyebrow] = "Booking Details",
        [UiStringKeys.PaymentPayToday] = "Pay Today",
        [UiStringKeys.PaymentSignature] = "Signature",
        [UiStringKeys.PaymentSummaryEyebrow] = "Payment Summary",
        [UiStringKeys.PaymentSummaryTitle] = "Today's payment",
        [UiStringKeys.PaymentPayNowBtn] = "Pay Now",
        [UiStringKeys.PaymentProceedTitle] = "Proceed to Payment",
        [UiStringKeys.PaymentContinueCheckout] = "Continue to Secure Checkout",

        // Gallery & Pricing Chrome
        [UiStringKeys.GalleryEyebrow] = "Gallery",
        [UiStringKeys.GalleryPrevPhoto] = "Previous photo",
        [UiStringKeys.GalleryNextPhoto] = "Next photo",
        [UiStringKeys.GalleryEmpty] = "No published gallery items found for this category.",
        [UiStringKeys.GalleryAll] = "All",
        [UiStringKeys.GalleryCheckAvailability] = "Check Availability",
        [UiStringKeys.GalleryBookTour] = "Book a Tour",
        [UiStringKeys.PricingDateAvailability] = "Date Availability",
        [UiStringKeys.PricingDateAvailableHeading] = "Good news, your date is available!",
        [UiStringKeys.PricingDateReservedHeading] = "That date has been reserved.",
        [UiStringKeys.PricingReserveDate] = "Reserve This Date",
        [UiStringKeys.PricingInquireDate] = "Inquire About This Date",
        [UiStringKeys.PricingFindAnotherDate] = "Find Another Date",
        [UiStringKeys.PricingNearbyAvailable] = "Nearby available dates",

        // Post-Event Review Submission Form & Dead-Link States
        [UiStringKeys.ReviewFormEyebrow] = "Verified Event Review",
        [UiStringKeys.ReviewFormHeadingFormat] = "Share your experience at {0}",
        [UiStringKeys.ReviewFormSubtitle] = "Thank you for celebrating with us. Your honest feedback helps future guests and our venue team.",
        [UiStringKeys.ReviewFormEventDateLabel] = "Event Date",
        [UiStringKeys.ReviewFormPackageLabel] = "Package",
        [UiStringKeys.ReviewFormSpaceLabel] = "Space",
        [UiStringKeys.ReviewFormRatingLegend] = "Overall Rating *",
        [UiStringKeys.ReviewFormRatingStarFormat] = "{0} of 5 stars",
        [UiStringKeys.ReviewFormRatingRequiredError] = "Please select a rating from 1 to 5 stars.",
        [UiStringKeys.ReviewFormTextLabel] = "Your Review *",
        [UiStringKeys.ReviewFormTextPlaceholder] = "Tell future guests what stood out about your event...",
        [UiStringKeys.ReviewFormTextRequiredError] = "Please write a few words about your experience.",
        [UiStringKeys.ReviewFormCharactersFormat] = "{0} / {1} characters",
        [UiStringKeys.ReviewFormDisplayNameLegend] = "How should your name appear?",
        [UiStringKeys.ReviewFormDisplayInitialOptionFormat] = "First name & last initial ({0})",
        [UiStringKeys.ReviewFormDisplayFullOptionFormat] = "Full name ({0})",
        [UiStringKeys.ReviewFormDisplayAnonymousOption] = "Anonymous (Verified Guest)",
        [UiStringKeys.ReviewFormConsentLabel] = "I give permission to publish my review and chosen display name on this venue's website.",
        [UiStringKeys.ReviewFormConsentRequiredError] = "Please confirm your permission to publish your review.",
        [UiStringKeys.ReviewFormSubmitBtn] = "Submit Review",
        [UiStringKeys.ReviewFormSubmittingBtn] = "Submitting...",
        [UiStringKeys.ReviewFormLoading] = "Checking your review link...",
        [UiStringKeys.ReviewFormReturnHome] = "Return to Venue Home",
        [UiStringKeys.ReviewSubmittedHeading] = "Thank you for your review",
        [UiStringKeys.ReviewSubmittedPendingBody] = "Your review has been received and will appear on the venue website once reviewed by the venue team.",
        [UiStringKeys.ReviewSubmittedPublishedBody] = "Your verified review has been published on the venue website.",
        [UiStringKeys.ReviewStateAlreadySubmittedHeading] = "Review already submitted",
        [UiStringKeys.ReviewStateAlreadySubmittedBody] = "Thank you! A review has already been recorded for this booking. Each invitation link can only be used once.",
        [UiStringKeys.ReviewStateExpiredHeading] = "This review link has expired",
        [UiStringKeys.ReviewStateExpiredBody] = "Review invitation links expire after the venue's response window. Please contact the venue directly if you would like to share feedback.",
        [UiStringKeys.ReviewStateRevokedHeading] = "This review link is no longer active",
        [UiStringKeys.ReviewStateRevokedBody] = "This invitation link is no longer active for this booking.",
        [UiStringKeys.ReviewStateOptedOutHeading] = "You have opted out of review requests",
        [UiStringKeys.ReviewStateOptedOutBody] = "You previously opted out of review invitations from this venue, so this link is inactive.",
        [UiStringKeys.ReviewStateInvalidHeading] = "We could not verify this review link",
        [UiStringKeys.ReviewStateInvalidBody] = "This review link is invalid or does not belong to this venue website. Please check the link from your email.",

        // Post-Event Review Emails & Signed Opt-Out Page
        [UiStringKeys.ReviewEmailRequestSubjectFormat] = "Share your experience at {0}",
        [UiStringKeys.ReviewEmailRequestHeadingFormat] = "How was your event at {0}?",
        [UiStringKeys.ReviewEmailGreetingFormat] = "Hello {0},",
        [UiStringKeys.ReviewEmailRequestBodyFormat] = "Thank you for hosting your event on {1} at {0}. If you have a moment, we would appreciate your honest review to help future guests.",
        [UiStringKeys.ReviewEmailPackageLineFormat] = "Booking package: {0}",
        [UiStringKeys.ReviewEmailCtaLabel] = "Leave a Verified Review",
        [UiStringKeys.ReviewEmailExpiryNoteFormat] = "This private single-use link does not require a login and remains active through {0}.",
        [UiStringKeys.ReviewEmailOptOutIntro] = "Prefer not to receive review requests from this venue?",
        [UiStringKeys.ReviewEmailOptOutLinkLabel] = "Opt out of review requests",
        [UiStringKeys.ReviewEmailReminderSubjectFormat] = "Reminder: Share your experience at {0}",
        [UiStringKeys.ReviewEmailReminderHeadingFormat] = "A quick reminder to share your review for {0}",
        [UiStringKeys.ReviewEmailReminderBodyFormat] = "Following up on your event on {1} at {0}. You can still share your honest feedback using the single-use link below.",
        [UiStringKeys.ReviewEmailReminderFooterNote] = "This is our only reminder for this booking. You will not receive further follow-ups.",
        [UiStringKeys.ReviewOptOutEyebrow] = "Review Preferences",
        [UiStringKeys.ReviewOptOutLoading] = "Updating your review preferences...",
        [UiStringKeys.ReviewOptOutConfirmedHeading] = "You have opted out of review requests",
        [UiStringKeys.ReviewOptOutConfirmedBodyFormat] = "You will no longer receive review invitations or reminders from {0}. Any active review links for your bookings with this venue have been deactivated.",
        [UiStringKeys.ReviewOptOutAlreadyHeading] = "Already opted out",
        [UiStringKeys.ReviewOptOutAlreadyBodyFormat] = "You are already opted out of review invitations from {0}. No further action is needed.",
        [UiStringKeys.ReviewOptOutInvalidHeading] = "We could not verify this opt-out link",
        [UiStringKeys.ReviewOptOutInvalidBody] = "This opt-out link is invalid or does not belong to this venue website."
    };

    private static readonly Dictionary<string, string> SpanishUsStrings = new(StringComparer.Ordinal)
    {
        // Navigation & Chrome
        [UiStringKeys.NavPrimaryAria] = "Navegación principal",
        [UiStringKeys.NavAccountMenuAria] = "Menú de cuenta y utilidades",
        [UiStringKeys.NavAccount] = "Cuenta",
        [UiStringKeys.NavToggleMenu] = "Abrir o cerrar navegación",
        [UiStringKeys.NavMobileAria] = "Navegación móvil",
        [UiStringKeys.NavCloseMenu] = "Cerrar menú de navegación",
        [UiStringKeys.NavMobilePrimaryAria] = "Navegación móvil principal",
        [UiStringKeys.LangLabel] = "Idioma",
        [UiStringKeys.LangSelectAria] = "Seleccionar idioma",
        [UiStringKeys.LangAvailableAria] = "Idiomas disponibles",
        [UiStringKeys.AccountSignOut] = "Cerrar sesión",

        // Footer
        [UiStringKeys.FooterContactUs] = "Contáctanos",
        [UiStringKeys.FooterAllRightsReserved] = "Todos los derechos reservados.",
        [UiStringKeys.FooterOpenInMapsFormat] = "Abrir la dirección de {0} en mapas",

        // 404 Page Not Found
        [UiStringKeys.NotFoundEyebrow] = "404 · Página no encontrada",
        [UiStringKeys.NotFoundHeading] = "No pudimos encontrar esa página",
        [UiStringKeys.NotFoundMessage] = "Es posible que la página que buscas se haya movido o ya no esté disponible. Regresa a la página principal o inicia sesión en tu cuenta.",
        [UiStringKeys.NotFoundReturnHome] = "Volver al inicio",
        [UiStringKeys.CommonSignIn] = "Iniciar sesión",

        // Shared Public Form Labels
        [UiStringKeys.FormFullName] = "Nombre completo",
        [UiStringKeys.FormEmail] = "Correo electrónico",
        [UiStringKeys.FormPhone] = "Teléfono",
        [UiStringKeys.FormPhoneOptional] = "Teléfono (opcional)",
        [UiStringKeys.FormEventType] = "Tipo de evento",
        [UiStringKeys.FormEventDate] = "Fecha del evento",
        [UiStringKeys.FormPreferredEventDate] = "Fecha preferida del evento",
        [UiStringKeys.FormPreferredEventDateOptional] = "Fecha preferida del evento (opcional)",
        [UiStringKeys.FormGuestCount] = "Cantidad estimada de invitados",
        [UiStringKeys.FormNotesOptional] = "Notas (opcional)",
        [UiStringKeys.FormTellUsAboutEvent] = "Cuéntanos sobre tu evento",
        [UiStringKeys.FormRequiredNote] = "* Obligatorio",

        // Book a Tour
        [UiStringKeys.TourEyebrow] = "Reservar una visita",
        [UiStringKeys.TourHeroHeading] = "Elige un recorrido por el salón que se ajuste a tu horario.",
        [UiStringKeys.TourHeroLead] = "Los horarios disponibles se consultan en vivo en nuestro calendario para que elijas fecha y hora para tu visita privada.",
        [UiStringKeys.TourConfirmedHeading] = "Visita privada confirmada",
        [UiStringKeys.TourDateLabel] = "Fecha de la visita",
        [UiStringKeys.TourSlotAvailable] = "Disponible",
        [UiStringKeys.TourSlotSelected] = "Seleccionado",
        [UiStringKeys.TourSlotBooked] = "Reservado",
        [UiStringKeys.TourSlotNoticeRequired] = "Requiere aviso previo",
        [UiStringKeys.TourReserveHeading] = "2. Reserva tu cita",
        [UiStringKeys.TourSubmitBtn] = "Confirmar visita privada",

        // Availability
        [UiStringKeys.AvailabilityEyebrow] = "Verificador de fechas",
        [UiStringKeys.AvailabilityHeading] = "Verificar disponibilidad de fecha",
        [UiStringKeys.AvailabilityLead] = "Selecciona la fecha deseada para ver la disponibilidad en tiempo real, explorar fechas cercanas abiertas o enviar una consulta a nuestro equipo.",
        [UiStringKeys.AvailabilityStepCheck] = "1. Verifica tu fecha",
        [UiStringKeys.AvailabilityTargetDate] = "Fecha deseada del evento",
        [UiStringKeys.AvailabilityCheckBtn] = "Verificar disponibilidad",
        [UiStringKeys.AvailabilityBookTourBtn] = "Reservar una visita privada",
        [UiStringKeys.AvailabilityCreateAccountBtn] = "Crear cuenta de cliente",
        [UiStringKeys.AvailabilityNearbyDates] = "Fechas cercanas disponibles:",
        [UiStringKeys.AvailabilityStepInquiry] = "2. Enviar una consulta",
        [UiStringKeys.AvailabilitySendRequestBtn] = "Enviar solicitud",
        [UiStringKeys.AvailabilityInquiryReceived] = "¡Consulta recibida!",

        // Payment
        [UiStringKeys.PaymentEyebrow] = "Pago del salón",
        [UiStringKeys.PaymentHeading] = "Pago sencillo y seguro para tu reserva de evento.",
        [UiStringKeys.PaymentLead] = "Elige un depósito o realiza un pago de saldo con un resumen claro antes de pagar.",
        [UiStringKeys.PaymentChoiceEyebrow] = "Opción de pago",
        [UiStringKeys.PaymentChoiceDeposit] = "Depósito",
        [UiStringKeys.PaymentChoiceBalance] = "Saldo restante",
        [UiStringKeys.PaymentDetailsEyebrow] = "Detalles de la reserva",
        [UiStringKeys.PaymentPayToday] = "Pagar hoy",
        [UiStringKeys.PaymentSignature] = "Firma",
        [UiStringKeys.PaymentSummaryEyebrow] = "Resumen del pago",
        [UiStringKeys.PaymentSummaryTitle] = "Pago de hoy",
        [UiStringKeys.PaymentPayNowBtn] = "Pagar ahora",
        [UiStringKeys.PaymentProceedTitle] = "Continuar al pago",
        [UiStringKeys.PaymentContinueCheckout] = "Continuar al pago seguro",

        // Gallery & Pricing Chrome
        [UiStringKeys.GalleryEyebrow] = "Galería",
        [UiStringKeys.GalleryPrevPhoto] = "Foto anterior",
        [UiStringKeys.GalleryNextPhoto] = "Foto siguiente",
        [UiStringKeys.GalleryEmpty] = "No se encontraron elementos publicados en la galería para esta categoría.",
        [UiStringKeys.GalleryAll] = "Todos",
        [UiStringKeys.GalleryCheckAvailability] = "Verificar disponibilidad",
        [UiStringKeys.GalleryBookTour] = "Reservar una visita",
        [UiStringKeys.PricingDateAvailability] = "Disponibilidad de fecha",
        [UiStringKeys.PricingDateAvailableHeading] = "¡Buenas noticias, tu fecha está disponible!",
        [UiStringKeys.PricingDateReservedHeading] = "Esa fecha ya ha sido reservada.",
        [UiStringKeys.PricingReserveDate] = "Reservar esta fecha",
        [UiStringKeys.PricingInquireDate] = "Consultar sobre esta fecha",
        [UiStringKeys.PricingFindAnotherDate] = "Buscar otra fecha",
        [UiStringKeys.PricingNearbyAvailable] = "Fechas cercanas disponibles",

        // Post-Event Review Submission Form & Dead-Link States
        [UiStringKeys.ReviewFormEyebrow] = "Reseña verificada del evento",
        [UiStringKeys.ReviewFormHeadingFormat] = "Comparte tu experiencia en {0}",
        [UiStringKeys.ReviewFormSubtitle] = "Gracias por celebrar con nosotros. Tu opinión honesta ayuda a futuros clientes y a nuestro equipo.",
        [UiStringKeys.ReviewFormEventDateLabel] = "Fecha del evento",
        [UiStringKeys.ReviewFormPackageLabel] = "Paquete",
        [UiStringKeys.ReviewFormSpaceLabel] = "Espacio",
        [UiStringKeys.ReviewFormRatingLegend] = "Calificación general *",
        [UiStringKeys.ReviewFormRatingStarFormat] = "{0} de 5 estrellas",
        [UiStringKeys.ReviewFormRatingRequiredError] = "Selecciona una calificación de 1 a 5 estrellas.",
        [UiStringKeys.ReviewFormTextLabel] = "Tu reseña *",
        [UiStringKeys.ReviewFormTextPlaceholder] = "Cuéntales a futuros clientes qué destacó de tu evento...",
        [UiStringKeys.ReviewFormTextRequiredError] = "Por favor escribe unas palabras sobre tu experiencia.",
        [UiStringKeys.ReviewFormCharactersFormat] = "{0} / {1} caracteres",
        [UiStringKeys.ReviewFormDisplayNameLegend] = "¿Cómo deseas mostrar tu nombre?",
        [UiStringKeys.ReviewFormDisplayInitialOptionFormat] = "Nombre e inicial del apellido ({0})",
        [UiStringKeys.ReviewFormDisplayFullOptionFormat] = "Nombre completo ({0})",
        [UiStringKeys.ReviewFormDisplayAnonymousOption] = "Anónimo (Cliente verificado)",
        [UiStringKeys.ReviewFormConsentLabel] = "Autorizo publicar mi reseña y el nombre elegido en el sitio web de este lugar.",
        [UiStringKeys.ReviewFormConsentRequiredError] = "Confirma tu autorización para publicar tu reseña.",
        [UiStringKeys.ReviewFormSubmitBtn] = "Enviar reseña",
        [UiStringKeys.ReviewFormSubmittingBtn] = "Enviando...",
        [UiStringKeys.ReviewFormLoading] = "Verificando tu enlace de reseña...",
        [UiStringKeys.ReviewFormReturnHome] = "Volver al inicio del lugar",
        [UiStringKeys.ReviewSubmittedHeading] = "Gracias por tu reseña",
        [UiStringKeys.ReviewSubmittedPendingBody] = "Recibimos tu reseña y aparecerá en el sitio web una vez revisada por el equipo del lugar.",
        [UiStringKeys.ReviewSubmittedPublishedBody] = "Tu reseña verificada ha sido publicada en el sitio web del lugar.",
        [UiStringKeys.ReviewStateAlreadySubmittedHeading] = "Reseña ya enviada",
        [UiStringKeys.ReviewStateAlreadySubmittedBody] = "¡Gracias! Ya se registró una reseña para esta reserva. Cada enlace de invitación es de un solo uso.",
        [UiStringKeys.ReviewStateExpiredHeading] = "Este enlace de reseña venció",
        [UiStringKeys.ReviewStateExpiredBody] = "Los enlaces de invitación vencen después del plazo configurado por el lugar. Contáctanos directamente si deseas compartir comentarios.",
        [UiStringKeys.ReviewStateRevokedHeading] = "Este enlace ya no está activo",
        [UiStringKeys.ReviewStateRevokedBody] = "Este enlace de invitación ya no está activo para esta reserva.",
        [UiStringKeys.ReviewStateOptedOutHeading] = "Has cancelado las solicitudes de reseña",
        [UiStringKeys.ReviewStateOptedOutBody] = "Anteriormente elegiste no recibir solicitudes de reseña de este lugar, por lo que este enlace está inactivo.",
        [UiStringKeys.ReviewStateInvalidHeading] = "No pudimos verificar este enlace de reseña",
        [UiStringKeys.ReviewStateInvalidBody] = "Este enlace no es válido o no corresponde al sitio web de este lugar. Revisa el enlace de tu correo electrónico.",

        // Post-Event Review Emails & Signed Opt-Out Page
        [UiStringKeys.ReviewEmailRequestSubjectFormat] = "Comparte tu experiencia en {0}",
        [UiStringKeys.ReviewEmailRequestHeadingFormat] = "¿Cómo fue tu evento en {0}?",
        [UiStringKeys.ReviewEmailGreetingFormat] = "Hola {0},",
        [UiStringKeys.ReviewEmailRequestBodyFormat] = "Gracias por celebrar tu evento el {1} en {0}. Si tienes un momento, agradeceríamos tu opinión honesta para ayudar a futuros clientes.",
        [UiStringKeys.ReviewEmailPackageLineFormat] = "Paquete reservado: {0}",
        [UiStringKeys.ReviewEmailCtaLabel] = "Dejar una reseña verificada",
        [UiStringKeys.ReviewEmailExpiryNoteFormat] = "Este enlace privado de un solo uso no requiere iniciar sesión y estará activo hasta el {0}.",
        [UiStringKeys.ReviewEmailOptOutIntro] = "¿Prefieres no recibir solicitudes de reseña de este lugar?",
        [UiStringKeys.ReviewEmailOptOutLinkLabel] = "Cancelar solicitudes de reseña",
        [UiStringKeys.ReviewEmailReminderSubjectFormat] = "Recordatorio: Comparte tu experiencia en {0}",
        [UiStringKeys.ReviewEmailReminderHeadingFormat] = "Un breve recordatorio para dejar tu reseña de {0}",
        [UiStringKeys.ReviewEmailReminderBodyFormat] = "En seguimiento a tu evento del {1} en {0}, todavía puedes compartir tu opinión honesta usando el enlace de un solo uso.",
        [UiStringKeys.ReviewEmailReminderFooterNote] = "Este es nuestro único recordatorio para esta reserva. No recibirás más mensajes de seguimiento.",
        [UiStringKeys.ReviewOptOutEyebrow] = "Preferencias de reseñas",
        [UiStringKeys.ReviewOptOutLoading] = "Actualizando tus preferencias...",
        [UiStringKeys.ReviewOptOutConfirmedHeading] = "Has cancelado las solicitudes de reseña",
        [UiStringKeys.ReviewOptOutConfirmedBodyFormat] = "Ya no recibirás invitaciones ni recordatorios de reseña de {0}. Se desactivaron los enlaces activos de tus reservas con este lugar.",
        [UiStringKeys.ReviewOptOutAlreadyHeading] = "Preferencia ya registrada",
        [UiStringKeys.ReviewOptOutAlreadyBodyFormat] = "Ya cancelaste las solicitudes de reseña de {0}. No necesitas hacer nada más.",
        [UiStringKeys.ReviewOptOutInvalidHeading] = "No pudimos verificar este enlace",
        [UiStringKeys.ReviewOptOutInvalidBody] = "Este enlace para cancelar solicitudes no es válido o no corresponde a este lugar."
    };

    private static readonly Dictionary<string, string> BengaliStrings = new(StringComparer.Ordinal)
    {
        // Navigation & Chrome
        [UiStringKeys.NavPrimaryAria] = "প্রধান নেভিগেশন",
        [UiStringKeys.NavAccountMenuAria] = "অ্যাকাউন্ট ও ইউটিলিটি মেনু",
        [UiStringKeys.NavAccount] = "অ্যাকাউন্ট",
        [UiStringKeys.NavToggleMenu] = "মেনু খুলুন বা বন্ধ করুন",
        [UiStringKeys.NavMobileAria] = "মোবাইল নেভিগেশন",
        [UiStringKeys.NavCloseMenu] = "নেভিগেশন মেনু বন্ধ করুন",
        [UiStringKeys.NavMobilePrimaryAria] = "মোবাইল প্রধান নেভিগেশন",
        [UiStringKeys.LangLabel] = "ভাষা",
        [UiStringKeys.LangSelectAria] = "ভাষা নির্বাচন করুন",
        [UiStringKeys.LangAvailableAria] = "উপলব্ধ ভাষাসমূহ",
        [UiStringKeys.AccountSignOut] = "সাইন আউট",

        // Footer
        [UiStringKeys.FooterContactUs] = "যোগাযোগ করুন",
        [UiStringKeys.FooterAllRightsReserved] = "সর্বস্বত্ব সংরক্ষিত।",
        [UiStringKeys.FooterOpenInMapsFormat] = "মানচিত্রে {0}-এর ঠিকানা খুলুন",

        // 404 Page Not Found
        [UiStringKeys.NotFoundEyebrow] = "৪০৪ · পৃষ্ঠাটি পাওয়া যায়নি",
        [UiStringKeys.NotFoundHeading] = "আমরা সেই পৃষ্ঠাটি খুঁজে পাইনি",
        [UiStringKeys.NotFoundMessage] = "আপনি যে পৃষ্ঠাটি খুঁজছেন তা সরানো হয়েছে বা আর উপলব্ধ নেই। মূল পৃষ্ঠায় ফিরে যান বা আপনার অ্যাকাউন্টে সাইন ইন করুন।",
        [UiStringKeys.NotFoundReturnHome] = "হোমে ফিরে যান",
        [UiStringKeys.CommonSignIn] = "সাইন ইন",

        // Shared Public Form Labels
        [UiStringKeys.FormFullName] = "পূর্ণ নাম",
        [UiStringKeys.FormEmail] = "ইমেইল ঠিকানা",
        [UiStringKeys.FormPhone] = "ফোন",
        [UiStringKeys.FormPhoneOptional] = "ফোন (ঐচ্ছিক)",
        [UiStringKeys.FormEventType] = "অনুষ্ঠানের ধরন",
        [UiStringKeys.FormEventDate] = "অনুষ্ঠানের তারিখ",
        [UiStringKeys.FormPreferredEventDate] = "পছন্দের অনুষ্ঠানের তারিখ",
        [UiStringKeys.FormPreferredEventDateOptional] = "পছন্দের অনুষ্ঠানের তারিখ (ঐচ্ছিক)",
        [UiStringKeys.FormGuestCount] = "আনুমানিক অতিথির সংখ্যা",
        [UiStringKeys.FormNotesOptional] = "নোট (ঐচ্ছিক)",
        [UiStringKeys.FormTellUsAboutEvent] = "আপনার অনুষ্ঠান সম্পর্কে জানান",
        [UiStringKeys.FormRequiredNote] = "* আবশ্যক",

        // Book a Tour
        [UiStringKeys.TourEyebrow] = "ট্যুর বুক করুন",
        [UiStringKeys.TourHeroHeading] = "আপনার সময়সূচি অনুযায়ী ভেন্যু পরিদর্শনের সময় বেছে নিন।",
        [UiStringKeys.TourHeroLead] = "আমাদের ভেন্যু ক্যালেন্ডারের সাথে সরাসরি মিলিয়ে উপলব্ধ সময় দেখানো হয়, যাতে আপনি ব্যক্তিগত পরিদর্শনের তারিখ ও সময় বেছে নিতে পারেন।",
        [UiStringKeys.TourConfirmedHeading] = "ব্যক্তিগত ট্যুর নিশ্চিত হয়েছে",
        [UiStringKeys.TourDateLabel] = "ট্যুরের তারিখ",
        [UiStringKeys.TourSlotAvailable] = "উপলব্ধ",
        [UiStringKeys.TourSlotSelected] = "নির্বাচিত",
        [UiStringKeys.TourSlotBooked] = "বুক করা হয়েছে",
        [UiStringKeys.TourSlotNoticeRequired] = "অগ্রিম নোটিশ প্রয়োজন",
        [UiStringKeys.TourReserveHeading] = "২. আপনার অ্যাপয়েন্টমেন্ট সংরক্ষণ করুন",
        [UiStringKeys.TourSubmitBtn] = "ব্যক্তিগত ট্যুর নিশ্চিত করুন",

        // Availability
        [UiStringKeys.AvailabilityEyebrow] = "তারিখ যাচাইকারী",
        [UiStringKeys.AvailabilityHeading] = "অনুষ্ঠানের তারিখের প্রাপ্যতা যাচাই করুন",
        [UiStringKeys.AvailabilityLead] = "আপনার পছন্দের অনুষ্ঠানের তারিখ নির্বাচন করে তাৎক্ষণিক প্রাপ্যতা দেখুন, কাছাকাছি ফাঁকা তারিখ খুঁজুন বা আমাদের দলের কাছে অনুরোধ পাঠান।",
        [UiStringKeys.AvailabilityStepCheck] = "১. আপনার তারিখ যাচাই করুন",
        [UiStringKeys.AvailabilityTargetDate] = "নির্ধারিত অনুষ্ঠানের তারিখ",
        [UiStringKeys.AvailabilityCheckBtn] = "প্রাপ্যতা যাচাই করুন",
        [UiStringKeys.AvailabilityBookTourBtn] = "ব্যক্তিগত ট্যুর বুক করুন",
        [UiStringKeys.AvailabilityCreateAccountBtn] = "গ্রাহক অ্যাকাউন্ট তৈরি করুন",
        [UiStringKeys.AvailabilityNearbyDates] = "কাছাকাছি উপলব্ধ তারিখ:",
        [UiStringKeys.AvailabilityStepInquiry] = "২. অনুষ্ঠানের অনুরোধ পাঠান",
        [UiStringKeys.AvailabilitySendRequestBtn] = "অনুরোধ পাঠান",
        [UiStringKeys.AvailabilityInquiryReceived] = "অনুরোধ গৃহীত হয়েছে!",

        // Payment
        [UiStringKeys.PaymentEyebrow] = "ভেন্যু পেমেন্ট",
        [UiStringKeys.PaymentHeading] = "আপনার বুকিংয়ের জন্য সহজ ও নিরাপদ পেমেন্ট।",
        [UiStringKeys.PaymentLead] = "চেকআউটের আগে স্পষ্ট সারসংক্ষেপসহ জমা বা বাকি অর্থ পরিশোধ বেছে নিন।",
        [UiStringKeys.PaymentChoiceEyebrow] = "পেমেন্টের ধরন",
        [UiStringKeys.PaymentChoiceDeposit] = "জমা",
        [UiStringKeys.PaymentChoiceBalance] = "বাকি টাকা",
        [UiStringKeys.PaymentDetailsEyebrow] = "বুকিংয়ের বিবরণ",
        [UiStringKeys.PaymentPayToday] = "আজকের পরিশোধ",
        [UiStringKeys.PaymentSignature] = "স্বাক্ষর",
        [UiStringKeys.PaymentSummaryEyebrow] = "পেমেন্টের সারসংক্ষেপ",
        [UiStringKeys.PaymentSummaryTitle] = "আজকের পেমেন্ট",
        [UiStringKeys.PaymentPayNowBtn] = "এখনই পরিশোধ করুন",
        [UiStringKeys.PaymentProceedTitle] = "পেমেন্টে এগিয়ে যান",
        [UiStringKeys.PaymentContinueCheckout] = "নিরাপদ চেকআউটে যান",

        // Gallery & Pricing Chrome
        [UiStringKeys.GalleryEyebrow] = "গ্যালারি",
        [UiStringKeys.GalleryPrevPhoto] = "আগের ছবি",
        [UiStringKeys.GalleryNextPhoto] = "পরের ছবি",
        [UiStringKeys.GalleryEmpty] = "এই বিভাগে কোনো প্রকাশিত গ্যালারি আইটেম পাওয়া যায়নি।",
        [UiStringKeys.GalleryAll] = "সব",
        [UiStringKeys.GalleryCheckAvailability] = "প্রাপ্যতা যাচাই করুন",
        [UiStringKeys.GalleryBookTour] = "ট্যুর বুক করুন",
        [UiStringKeys.PricingDateAvailability] = "তারিখের প্রাপ্যতা",
        [UiStringKeys.PricingDateAvailableHeading] = "সুখবর, আপনার তারিখটি উপলব্ধ আছে!",
        [UiStringKeys.PricingDateReservedHeading] = "এই তারিখটি ইতিমধ্যেই সংরক্ষিত আছে।",
        [UiStringKeys.PricingReserveDate] = "এই তারিখ সংরক্ষণ করুন",
        [UiStringKeys.PricingInquireDate] = "এই তারিখ সম্পর্কে জিজ্ঞাসা করুন",
        [UiStringKeys.PricingFindAnotherDate] = "অন্য তারিখ খুঁজুন",
        [UiStringKeys.PricingNearbyAvailable] = "কাছাকাছি উপলব্ধ তারিখ",

        // Post-Event Review Submission Form & Dead-Link States
        [UiStringKeys.ReviewFormEyebrow] = "যাচাইকৃত অনুষ্ঠানের রিভিউ",
        [UiStringKeys.ReviewFormHeadingFormat] = "{0}-এ আপনার অভিজ্ঞতা শেয়ার করুন",
        [UiStringKeys.ReviewFormSubtitle] = "আমাদের সাথে উদযাপন করার জন্য ধন্যবাদ। আপনার সৎ মতামত ভবিষ্যৎ অতিথি ও আমাদের দলকে সহায়তা করে।",
        [UiStringKeys.ReviewFormEventDateLabel] = "অনুষ্ঠানের তারিখ",
        [UiStringKeys.ReviewFormPackageLabel] = "প্যাকেজ",
        [UiStringKeys.ReviewFormSpaceLabel] = "স্থান",
        [UiStringKeys.ReviewFormRatingLegend] = "সামগ্রিক রেটিং *",
        [UiStringKeys.ReviewFormRatingStarFormat] = "৫ এর মধ্যে {0} স্টার",
        [UiStringKeys.ReviewFormRatingRequiredError] = "অনুগ্রহ করে ১ থেকে ৫ স্টারের মধ্যে একটি রেটিং নির্বাচন করুন।",
        [UiStringKeys.ReviewFormTextLabel] = "আপনার রিভিউ *",
        [UiStringKeys.ReviewFormTextPlaceholder] = "আপনার অনুষ্ঠানের অভিজ্ঞতা সম্পর্কে লিখুন...",
        [UiStringKeys.ReviewFormTextRequiredError] = "অনুগ্রহ করে আপনার অভিজ্ঞতা সম্পর্কে কিছু লিখুন।",
        [UiStringKeys.ReviewFormCharactersFormat] = "{0} / {1} অক্ষর",
        [UiStringKeys.ReviewFormDisplayNameLegend] = "আপনার নাম কীভাবে দেখাতে চান?",
        [UiStringKeys.ReviewFormDisplayInitialOptionFormat] = "প্রথম নাম ও শেষ নামের আদ্যক্ষর ({0})",
        [UiStringKeys.ReviewFormDisplayFullOptionFormat] = "পূর্ণ নাম ({0})",
        [UiStringKeys.ReviewFormDisplayAnonymousOption] = "বেনামী (যাচাইকৃত অতিথি)",
        [UiStringKeys.ReviewFormConsentLabel] = "এই ভেন্যুর ওয়েবসাইটে আমার রিভিউ এবং নির্বাচিত নাম প্রকাশ করার অনুমতি দিচ্ছি।",
        [UiStringKeys.ReviewFormConsentRequiredError] = "আপনার রিভিউ প্রকাশের অনুমতি নিশ্চিত করুন।",
        [UiStringKeys.ReviewFormSubmitBtn] = "রিভিউ জমা দিন",
        [UiStringKeys.ReviewFormSubmittingBtn] = "জমা দেওয়া হচ্ছে...",
        [UiStringKeys.ReviewFormLoading] = "আপনার রিভিউ লিংক যাচাই করা হচ্ছে...",
        [UiStringKeys.ReviewFormReturnHome] = "ভেন্যু হোমে ফিরে যান",
        [UiStringKeys.ReviewSubmittedHeading] = "আপনার রিভিউর জন্য ধন্যবাদ",
        [UiStringKeys.ReviewSubmittedPendingBody] = "আপনার রিভিউ গ্রহণ করা হয়েছে এবং ভেন্যু দলের পর্যালোচনার পর ওয়েবসাইটে প্রদর্শিত হবে।",
        [UiStringKeys.ReviewSubmittedPublishedBody] = "আপনার যাচাইকৃত রিভিউ ভেন্যুর ওয়েবসাইটে প্রকাশিত হয়েছে।",
        [UiStringKeys.ReviewStateAlreadySubmittedHeading] = "রিভিউ ইতিমধ্যেই জমা দেওয়া হয়েছে",
        [UiStringKeys.ReviewStateAlreadySubmittedBody] = "ধন্যবাদ! এই বুকিংয়ের জন্য ইতিমধ্যেই একটি রিভিউ সংরক্ষিত হয়েছে। প্রতিটি লিংক শুধুমাত্র একবার ব্যবহার করা যায়।",
        [UiStringKeys.ReviewStateExpiredHeading] = "এই রিভিউ লিংকের মেয়াদ শেষ হয়েছে",
        [UiStringKeys.ReviewStateExpiredBody] = "নির্দিষ্ট সময়ের পর রিভিউ লিংকের মেয়াদ শেষ হয়ে যায়। মতামত জানাতে সরাসরি ভেন্যুর সাথে যোগাযোগ করুন।",
        [UiStringKeys.ReviewStateRevokedHeading] = "এই রিভিউ লিংকটি আর সক্রিয় নয়",
        [UiStringKeys.ReviewStateRevokedBody] = "এই বুকিংয়ের জন্য এই আমন্ত্রণ লিংকটি আর সক্রিয় নেই।",
        [UiStringKeys.ReviewStateOptedOutHeading] = "আপনি রিভিউ অনুরোধ বন্ধ করেছেন",
        [UiStringKeys.ReviewStateOptedOutBody] = "আপনি পূর্বে এই ভেন্যু থেকে রিভিউ অনুরোধ না পাওয়ার সিদ্ধান্ত নিয়েছেন, তাই এই লিংকটি নিষ্ক্রিয়।",
        [UiStringKeys.ReviewStateInvalidHeading] = "এই রিভিউ লিংকটি যাচাই করা যায়নি",
        [UiStringKeys.ReviewStateInvalidBody] = "লিংকটি সঠিক নয় বা এই ভেন্যু ওয়েবসাইটের সাথে মেলে না। অনুগ্রহ করে আপনার ইমেইলের লিংকটি পরীক্ষা করুন।",

        // Post-Event Review Emails & Signed Opt-Out Page
        [UiStringKeys.ReviewEmailRequestSubjectFormat] = "{0}-এ আপনার অভিজ্ঞতা শেয়ার করুন",
        [UiStringKeys.ReviewEmailRequestHeadingFormat] = "{0}-এ আপনার অনুষ্ঠান কেমন ছিল?",
        [UiStringKeys.ReviewEmailGreetingFormat] = "প্রিয় {0},",
        [UiStringKeys.ReviewEmailRequestBodyFormat] = "{1} তারিখে {0}-এ আপনার অনুষ্ঠান আয়োজনের জন্য ধন্যবাদ। সময় থাকলে ভবিষ্যৎ অতিথিদের সহায়তার জন্য আপনার সৎ মতামত জানাতে পারেন।",
        [UiStringKeys.ReviewEmailPackageLineFormat] = "বুকিং প্যাকেজ: {0}",
        [UiStringKeys.ReviewEmailCtaLabel] = "যাচাইকৃত রিভিউ লিখুন",
        [UiStringKeys.ReviewEmailExpiryNoteFormat] = "এই ব্যক্তিগত এককালীন লিংকের জন্য লগইন প্রয়োজন নেই এবং এটি {0} পর্যন্ত সক্রিয় থাকবে।",
        [UiStringKeys.ReviewEmailOptOutIntro] = "এই ভেন্যু থেকে রিভিউ অনুরোধ পেতে চান না?",
        [UiStringKeys.ReviewEmailOptOutLinkLabel] = "রিভিউ অনুরোধ বন্ধ করুন",
        [UiStringKeys.ReviewEmailReminderSubjectFormat] = "অনুস্মারক: {0}-এ আপনার অভিজ্ঞতা শেয়ার করুন",
        [UiStringKeys.ReviewEmailReminderHeadingFormat] = "{0}-এর জন্য রিভিউ দেওয়ার সংক্ষিপ্ত অনুস্মারক",
        [UiStringKeys.ReviewEmailReminderBodyFormat] = "{1} তারিখে {0}-এ আপনার অনুষ্ঠান সম্পর্কে এখনো নিচের এককালীন লিংকের মাধ্যমে আপনার সৎ মতামত শেয়ার করতে পারেন।",
        [UiStringKeys.ReviewEmailReminderFooterNote] = "এই বুকিংয়ের জন্য এটিই আমাদের একমাত্র অনুস্মারক। আর কোনো বার্তা পাঠানো হবে না।",
        [UiStringKeys.ReviewOptOutEyebrow] = "রিভিউ পছন্দসমূহ",
        [UiStringKeys.ReviewOptOutLoading] = "আপনার রিভিউ পছন্দ আপডেট করা হচ্ছে...",
        [UiStringKeys.ReviewOptOutConfirmedHeading] = "আপনি রিভিউ অনুরোধ বন্ধ করেছেন",
        [UiStringKeys.ReviewOptOutConfirmedBodyFormat] = "আপনি আর {0} থেকে রিভিউ আমন্ত্রণ বা অনুস্মারক পাবেন না। এই ভেন্যুর সক্রিয় রিভিউ লিংকগুলো নিষ্ক্রিয় করা হয়েছে।",
        [UiStringKeys.ReviewOptOutAlreadyHeading] = "ইতিমধ্যেই বন্ধ করা হয়েছে",
        [UiStringKeys.ReviewOptOutAlreadyBodyFormat] = "আপনি ইতিমধ্যেই {0} থেকে রিভিউ অনুরোধ বন্ধ করেছেন। আর কোনো পদক্ষেপের প্রয়োজন নেই।",
        [UiStringKeys.ReviewOptOutInvalidHeading] = "এই অপ্ট-আউট লিংকটি যাচাই করা যায়নি",
        [UiStringKeys.ReviewOptOutInvalidBody] = "এই লিংকটি সঠিক নয় বা এই ভেন্যু ওয়েবসাইটের সাথে মেলে না।"
    };

    private static readonly Dictionary<string, string> NepaliStrings = new(StringComparer.Ordinal)
    {
        // Navigation & Chrome
        [UiStringKeys.NavPrimaryAria] = "मुख्य नेभिगेसन",
        [UiStringKeys.NavAccountMenuAria] = "खाता र उपयोगिता मेनु",
        [UiStringKeys.NavAccount] = "खाता",
        [UiStringKeys.NavToggleMenu] = "मेनु खोल्नुहोस् वा बन्द गर्नुहोस्",
        [UiStringKeys.NavMobileAria] = "मोबाइल नेभिगेसन",
        [UiStringKeys.NavCloseMenu] = "नेभिगेसन मेनु बन्द गर्नुहोस्",
        [UiStringKeys.NavMobilePrimaryAria] = "मोबाइल मुख्य नेभिगेसन",
        [UiStringKeys.LangLabel] = "भाषा",
        [UiStringKeys.LangSelectAria] = "भाषा छान्नुहोस्",
        [UiStringKeys.LangAvailableAria] = "उपलब्ध भाषाहरू",
        [UiStringKeys.AccountSignOut] = "साइन आउट",

        // Footer
        [UiStringKeys.FooterContactUs] = "सम्पर्क गर्नुहोस्",
        [UiStringKeys.FooterAllRightsReserved] = "सबै अधिकार सुरक्षित।",
        [UiStringKeys.FooterOpenInMapsFormat] = "नक्सामा {0} को ठेगाना खोल्नुहोस्",

        // 404 Page Not Found
        [UiStringKeys.NotFoundEyebrow] = "४०४ · पृष्ठ फेला परेन",
        [UiStringKeys.NotFoundHeading] = "हामीले त्यो पृष्ठ फेला पार्न सकेनौं",
        [UiStringKeys.NotFoundMessage] = "तपाईंले खोज्नुभएको पृष्ठ सरेको हुन सक्छ वा अब उपलब्ध छैन। गृह पृष्ठमा फर्कनुहोस् वा आफ्नो खातामा साइन इन गर्नुहोस्।",
        [UiStringKeys.NotFoundReturnHome] = "गृह पृष्ठमा फर्कनुहोस्",
        [UiStringKeys.CommonSignIn] = "साइन इन",

        // Shared Public Form Labels
        [UiStringKeys.FormFullName] = "पूरा नाम",
        [UiStringKeys.FormEmail] = "इमेल ठेगाना",
        [UiStringKeys.FormPhone] = "फोन",
        [UiStringKeys.FormPhoneOptional] = "फोन (ऐच्छिक)",
        [UiStringKeys.FormEventType] = "कार्यक्रमको प्रकार",
        [UiStringKeys.FormEventDate] = "कार्यक्रमको मिति",
        [UiStringKeys.FormPreferredEventDate] = "चाहेको कार्यक्रम मिति",
        [UiStringKeys.FormPreferredEventDateOptional] = "चाहेको कार्यक्रम मिति (ऐच्छिक)",
        [UiStringKeys.FormGuestCount] = "अनुमानित पाहुना संख्या",
        [UiStringKeys.FormNotesOptional] = "टिप्पणी (ऐच्छिक)",
        [UiStringKeys.FormTellUsAboutEvent] = "आफ्नो कार्यक्रमबारे बताउनुहोस्",
        [UiStringKeys.FormRequiredNote] = "* आवश्यक",

        // Book a Tour
        [UiStringKeys.TourEyebrow] = "भ्रमण बुक गर्नुहोस्",
        [UiStringKeys.TourHeroHeading] = "आफ्नो समयतालिका मिल्ने स्थान अवलोकन छान्नुहोस्।",
        [UiStringKeys.TourHeroLead] = "हाम्रो क्यालेन्डरसँग प्रत्यक्ष मिलान गरी उपलब्ध समय देखाइन्छ, ताकि तपाईं निजी भ्रमणको मिति र समय छान्न सक्नुहोस्।",
        [UiStringKeys.TourConfirmedHeading] = "निजी भ्रमण पुष्टि भयो",
        [UiStringKeys.TourDateLabel] = "भ्रमण मिति",
        [UiStringKeys.TourSlotAvailable] = "उपलब्ध",
        [UiStringKeys.TourSlotSelected] = "छानिएको",
        [UiStringKeys.TourSlotBooked] = "बुक भइसकेको",
        [UiStringKeys.TourSlotNoticeRequired] = "अग्रिम सूचना आवश्यक",
        [UiStringKeys.TourReserveHeading] = "२. आफ्नो भेटघाट सुरक्षित गर्नुहोस्",
        [UiStringKeys.TourSubmitBtn] = "निजी भ्रमण पुष्टि गर्नुहोस्",

        // Availability
        [UiStringKeys.AvailabilityEyebrow] = "मिति जाँचकर्ता",
        [UiStringKeys.AvailabilityHeading] = "कार्यक्रम मितिको उपलब्धता जाँच गर्नुहोस्",
        [UiStringKeys.AvailabilityLead] = "आफ्नो चाहेको मिति छानेर वास्तविक-समय उपलब्धता हेर्नुहोस्, नजिकका खाली मितिहरू हेर्नुहोस् वा हाम्रो टोलीलाई अनुरोध पठाउनुहोस्।",
        [UiStringKeys.AvailabilityStepCheck] = "१. आफ्नो मिति जाँच गर्नुहोस्",
        [UiStringKeys.AvailabilityTargetDate] = "लक्षित कार्यक्रम मिति",
        [UiStringKeys.AvailabilityCheckBtn] = "उपलब्धता जाँच गर्नुहोस्",
        [UiStringKeys.AvailabilityBookTourBtn] = "निजी भ्रमण बुक गर्नुहोस्",
        [UiStringKeys.AvailabilityCreateAccountBtn] = "ग्राहक खाता बनाउनुहोस्",
        [UiStringKeys.AvailabilityNearbyDates] = "नजिकका उपलब्ध मितिहरू:",
        [UiStringKeys.AvailabilityStepInquiry] = "२. कार्यक्रम अनुरोध पठाउनुहोस्",
        [UiStringKeys.AvailabilitySendRequestBtn] = "अनुरोध पठाउनुहोस्",
        [UiStringKeys.AvailabilityInquiryReceived] = "अनुरोध प्राप्त भयो!",

        // Payment
        [UiStringKeys.PaymentEyebrow] = "स्थान भुक्तानी",
        [UiStringKeys.PaymentHeading] = "तपाईंको कार्यक्रम बुकिङको लागि सरल र सुरक्षित भुक्तानी।",
        [UiStringKeys.PaymentLead] = "चेकआउट अघि स्पष्ट सारांशसहित धरौटी वा बाँकी रकम भुक्तानी छान्नुहोस्।",
        [UiStringKeys.PaymentChoiceEyebrow] = "भुक्तानी विकल्प",
        [UiStringKeys.PaymentChoiceDeposit] = "धरौटी",
        [UiStringKeys.PaymentChoiceBalance] = "बाँकी रकम",
        [UiStringKeys.PaymentDetailsEyebrow] = "बुकिङ विवरण",
        [UiStringKeys.PaymentPayToday] = "आजको भुक्तानी",
        [UiStringKeys.PaymentSignature] = "हस्ताक्षर",
        [UiStringKeys.PaymentSummaryEyebrow] = "भुक्तानी सारांश",
        [UiStringKeys.PaymentSummaryTitle] = "आजको भुक्तानी",
        [UiStringKeys.PaymentPayNowBtn] = "अहिले भुक्तानी गर्नुहोस्",
        [UiStringKeys.PaymentProceedTitle] = "भुक्तानीमा अगाडि बढ्नुहोस्",
        [UiStringKeys.PaymentContinueCheckout] = "सुरक्षित चेकआउटमा जानुहोस्",

        // Gallery & Pricing Chrome
        [UiStringKeys.GalleryEyebrow] = "ग्यालेरी",
        [UiStringKeys.GalleryPrevPhoto] = "अघिल्लो फोटो",
        [UiStringKeys.GalleryNextPhoto] = "अर्को फोटो",
        [UiStringKeys.GalleryEmpty] = "यस श्रेणीका लागि कुनै प्रकाशित ग्यालेरी सामग्री फेला परेन।",
        [UiStringKeys.GalleryAll] = "सबै",
        [UiStringKeys.GalleryCheckAvailability] = "उपलब्धता जाँच गर्नुहोस्",
        [UiStringKeys.GalleryBookTour] = "भ्रमण बुक गर्नुहोस्",
        [UiStringKeys.PricingDateAvailability] = "मिति उपलब्धता",
        [UiStringKeys.PricingDateAvailableHeading] = "खुसीको खबर, तपाईंको मिति उपलब्ध छ!",
        [UiStringKeys.PricingDateReservedHeading] = "त्यो मिति पहिले नै सुरक्षित गरिएको छ।",
        [UiStringKeys.PricingReserveDate] = "यो मिति सुरक्षित गर्नुहोस्",
        [UiStringKeys.PricingInquireDate] = "यस मितिबारे सोधपुछ गर्नुहोस्",
        [UiStringKeys.PricingFindAnotherDate] = "अर्को मिति खोज्नुहोस्",
        [UiStringKeys.PricingNearbyAvailable] = "नजिकका उपलब्ध मितिहरू",

        // Post-Event Review Submission Form & Dead-Link States
        [UiStringKeys.ReviewFormEyebrow] = "प्रमाणित कार्यक्रम समीक्षा",
        [UiStringKeys.ReviewFormHeadingFormat] = "{0} मा तपाईंको अनुभव साझा गर्नुहोस्",
        [UiStringKeys.ReviewFormSubtitle] = "हामीसँग उत्सव मनाउनुभएकोमा धन्यवाद। तपाईंको इमानदार प्रतिक्रियाले भावी पाहुना र हाम्रो टोलीलाई मद्दत गर्छ।",
        [UiStringKeys.ReviewFormEventDateLabel] = "कार्यक्रमको मिति",
        [UiStringKeys.ReviewFormPackageLabel] = "प्याकेज",
        [UiStringKeys.ReviewFormSpaceLabel] = "स्थान",
        [UiStringKeys.ReviewFormRatingLegend] = "समग्र मूल्याङ्कन *",
        [UiStringKeys.ReviewFormRatingStarFormat] = "५ मध्ये {0} तारा",
        [UiStringKeys.ReviewFormRatingRequiredError] = "कृपया १ देखि ५ तारा बीचको मूल्याङ्कन छान्नुहोस्।",
        [UiStringKeys.ReviewFormTextLabel] = "तपाईंको समीक्षा *",
        [UiStringKeys.ReviewFormTextPlaceholder] = "तपाईंको कार्यक्रमको अनुभवबारे लेख्नुहोस्...",
        [UiStringKeys.ReviewFormTextRequiredError] = "कृपया आफ्नो अनुभवबारे केही शब्द लेख्नुहोस्।",
        [UiStringKeys.ReviewFormCharactersFormat] = "{0} / {1} अक्षर",
        [UiStringKeys.ReviewFormDisplayNameLegend] = "तपाईंको नाम कसरी देखाउन चाहनुहुन्छ?",
        [UiStringKeys.ReviewFormDisplayInitialOptionFormat] = "पहिलो नाम र थरको पहिलो अक्षर ({0})",
        [UiStringKeys.ReviewFormDisplayFullOptionFormat] = "पूरा नाम ({0})",
        [UiStringKeys.ReviewFormDisplayAnonymousOption] = "अज्ञात (प्रमाणित पाहुना)",
        [UiStringKeys.ReviewFormConsentLabel] = "म मेरो समीक्षा र छानिएको नाम यस स्थानको वेबसाइटमा प्रकाशित गर्न अनुमति दिन्छु।",
        [UiStringKeys.ReviewFormConsentRequiredError] = "कृपया आफ्नो समीक्षा प्रकाशित गर्ने अनुमति पुष्टि गर्नुहोस्।",
        [UiStringKeys.ReviewFormSubmitBtn] = "समीक्षा पठाउनुहोस्",
        [UiStringKeys.ReviewFormSubmittingBtn] = "पठाइँदैछ...",
        [UiStringKeys.ReviewFormLoading] = "तपाईंको समीक्षा लिङ्क जाँच गरिँदैछ...",
        [UiStringKeys.ReviewFormReturnHome] = "मुख्य पृष्ठमा फर्कनुहोस्",
        [UiStringKeys.ReviewSubmittedHeading] = "तपाईंको समीक्षाको लागि धन्यवाद",
        [UiStringKeys.ReviewSubmittedPendingBody] = "तपाईंको समीक्षा प्राप्त भयो र स्थान टोलीको समीक्षापछि वेबसाइटमा देखिनेछ।",
        [UiStringKeys.ReviewSubmittedPublishedBody] = "तपाईंको प्रमाणित समीक्षा स्थानको वेबसाइटमा प्रकाशित भएको छ।",
        [UiStringKeys.ReviewStateAlreadySubmittedHeading] = "समीक्षा पहिले नै पठाइसकिएको छ",
        [UiStringKeys.ReviewStateAlreadySubmittedBody] = "धन्यवाद! यस बुकिङको लागि समीक्षा पहिले नै दर्ता भइसकेको छ। प्रत्येक लिङ्क एक पटक मात्र प्रयोग गर्न सकिन्छ।",
        [UiStringKeys.ReviewStateExpiredHeading] = "यो समीक्षा लिङ्कको म्याद सकिएको छ",
        [UiStringKeys.ReviewStateExpiredBody] = "समीक्षा लिङ्कहरू निर्धारित अवधिपछि समाप्त हुन्छन्। प्रतिक्रिया साझा गर्न कृपया स्थानसँग सिधै सम्पर्क गर्नुहोस्।",
        [UiStringKeys.ReviewStateRevokedHeading] = "यो समीक्षा लिङ्क अब सक्रिय छैन",
        [UiStringKeys.ReviewStateRevokedBody] = "यो बुकिङको लागि यो निमन्त्रणा लिङ्क अब सक्रिय छैन।",
        [UiStringKeys.ReviewStateOptedOutHeading] = "तपाईंले समीक्षा अनुरोध बन्द गर्नुभएको छ",
        [UiStringKeys.ReviewStateOptedOutBody] = "तपाईंले पहिले नै यस स्थानबाट समीक्षा अनुरोध नलिने छनौट गर्नुभएकोले यो लिङ्क निष्क्रिय छ।",
        [UiStringKeys.ReviewStateInvalidHeading] = "यो समीक्षा लिङ्क प्रमाणित गर्न सकिएन",
        [UiStringKeys.ReviewStateInvalidBody] = "यो लिङ्क अमान्य छ वा यस स्थानको वेबसाइटसँग मेल खाँदैन। कृपया इमेलको लिङ्क जाँच गर्नुहोस्।",

        // Post-Event Review Emails & Signed Opt-Out Page
        [UiStringKeys.ReviewEmailRequestSubjectFormat] = "{0} मा तपाईंको अनुभव साझा गर्नुहोस्",
        [UiStringKeys.ReviewEmailRequestHeadingFormat] = "{0} मा तपाईंको कार्यक्रम कस्तो रह्यो?",
        [UiStringKeys.ReviewEmailGreetingFormat] = "नमस्ते {0},",
        [UiStringKeys.ReviewEmailRequestBodyFormat] = "{1} मा {0} मा कार्यक्रम आयोजना गर्नुभएकोमा धन्यवाद। समय मिलेमा भावी पाहुनालाई मद्दत गर्न आफ्नो इमानदार समीक्षा दिनुहोस्।",
        [UiStringKeys.ReviewEmailPackageLineFormat] = "बुकिङ प्याकेज: {0}",
        [UiStringKeys.ReviewEmailCtaLabel] = "प्रमाणित समीक्षा लेख्नुहोस्",
        [UiStringKeys.ReviewEmailExpiryNoteFormat] = "यो निजी एक-पटक प्रयोग हुने लिङ्कलाई लगइन आवश्यक पर्दैन र {0} सम्म सक्रिय रहनेछ।",
        [UiStringKeys.ReviewEmailOptOutIntro] = "यस स्थानबाट समीक्षा अनुरोध प्राप्त गर्न चाहनुहुन्न?",
        [UiStringKeys.ReviewEmailOptOutLinkLabel] = "समीक्षा अनुरोध बन्द गर्नुहोस्",
        [UiStringKeys.ReviewEmailReminderSubjectFormat] = "स्मरणपत्र: {0} मा तपाईंको अनुभव साझा गर्नुहोस्",
        [UiStringKeys.ReviewEmailReminderHeadingFormat] = "{0} को समीक्षा साझा गर्ने सानो स्मरणपत्र",
        [UiStringKeys.ReviewEmailReminderBodyFormat] = "{1} मा {0} मा भएको तपाईंको कार्यक्रमबारे अझै तलको एक-पटक प्रयोग हुने लिङ्कमार्फत इमानदार प्रतिक्रिया दिन सक्नुहुन्छ।",
        [UiStringKeys.ReviewEmailReminderFooterNote] = "यो बुकिङका लागि यो हाम्रो एकमात्र स्मरणपत्र हो। थप सन्देश पठाइने छैन।",
        [UiStringKeys.ReviewOptOutEyebrow] = "समीक्षा प्राथमिकता",
        [UiStringKeys.ReviewOptOutLoading] = "तपाईंको समीक्षा प्राथमिकता अद्यावधिक गरिँदैछ...",
        [UiStringKeys.ReviewOptOutConfirmedHeading] = "तपाईंले समीक्षा अनुरोध बन्द गर्नुभएको छ",
        [UiStringKeys.ReviewOptOutConfirmedBodyFormat] = "अब तपाईंलाई {0} बाट समीक्षा निमन्त्रणा वा स्मरणपत्र आउने छैन। यस स्थानका सक्रिय समीक्षा लिङ्कहरू निष्क्रिय गरिएका छन्।",
        [UiStringKeys.ReviewOptOutAlreadyHeading] = "पहिले नै बन्द गरिएको छ",
        [UiStringKeys.ReviewOptOutAlreadyBodyFormat] = "तपाईंले पहिले नै {0} बाट समीक्षा अनुरोध बन्द गरिसक्नुभएको छ। थप केही गर्नुपर्दैन।",
        [UiStringKeys.ReviewOptOutInvalidHeading] = "यो अप्ट-आउट लिङ्क प्रमाणित गर्न सकिएन",
        [UiStringKeys.ReviewOptOutInvalidBody] = "यो लिङ्क अमान्य छ वा यस स्थानको वेबसाइटसँग मेल खाँदैन।"
    };

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> BuiltInByCulture =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["en-US"] = EnglishStrings,
            ["en"] = EnglishStrings,
            ["es-US"] = SpanishUsStrings,
            ["es"] = SpanishUsStrings,
            ["bn"] = BengaliStrings,
            ["ne"] = NepaliStrings
        };

    public static IReadOnlyList<string> AllKeys { get; } = EnglishStrings.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    public static string GetCategory(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return "general";
        }

        var dotIndex = key.IndexOf('.');
        return dotIndex > 0 ? key[..dotIndex] : "general";
    }

    public static bool TryGetBuiltIn(string? cultureCode, string key, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(cultureCode) || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        if (BuiltInByCulture.TryGetValue(cultureCode.Trim(), out var table)
            && table.TryGetValue(key, out var found)
            && !string.IsNullOrWhiteSpace(found))
        {
            value = found;
            return true;
        }

        return false;
    }

    public static string GetEnglishDefault(string key) =>
        EnglishStrings.TryGetValue(key, out var value) ? value : key;
}
