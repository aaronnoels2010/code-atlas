000010 IDENTIFICATION DIVISION.                                         OLDREP01
000020 PROGRAM-ID. OLDREP.                                              OLDREP02
000030* LEGACY REPORT, FIXED FORMAT, LIVES UNDER LEGACY.                OLDREP03
000040 DATA DIVISION.                                                   OLDREP04
000050 WORKING-STORAGE SECTION.                                         OLDREP05
000060 01  WS-LINE                 PIC X(40) VALUE                      OLDREP06
000070     'A LONG LITERAL THAT RUNS TO THE LAST COLUMN OF THE LINE AND OLDREP07
000080-    'ENDS HERE'.                                                 OLDREP08
000090 PROCEDURE DIVISION.                                              OLDREP09
000100 REPORT-PARA.                                                     OLDREP10
000110*    CALL 'GHOSTPGM'                                              OLDREP11
000120     CALL 'INVOICE'                                               OLDREP12
000130     GOBACK.                                                      OLDREP13
